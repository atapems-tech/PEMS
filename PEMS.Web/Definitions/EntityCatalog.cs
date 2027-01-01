using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;

namespace PEMS.Web.Definitions;

/// <summary>A table a definition names: its key, the columns it may read with their types, and who may write which of them from a feed or an import. A table no
/// permission set names is written by nobody.</summary>
public sealed record EntityRegistration(string Name, string KeyProperty, IReadOnlyDictionary<string, Type> Columns)
{
    public IEnumerable<string> Readable => Columns.Keys;
    public string? CreatePermission { get; init; }
    public string? EditPermission { get; init; }
    /// <summary>The roles that may write; null: every role with the permission.</summary>
    public IReadOnlyCollection<string>? WriteRoles { get; init; }
    public IReadOnlySet<string> Writable { get; init; } = new HashSet<string>();
    public bool IsWritten => Writable.Count > 0;

    /// <summary>Whether the user may do this write: the permission and the roles of the permission set, never the definition's say-so.</summary>
    public async Task<bool> MayWriteAsync(IServiceProvider services, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => IsWritten && (WriteRoles is null || WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct);

    /// <summary>The table of a class; null for one without a key of one column.</summary>
    public static EntityRegistration? Of(Type type)
    {
        var plain = type.GetProperties().Where(p => EntityJson.Supported(p.PropertyType) && !p.IsSecret()).ToList();
        var key = plain.Find(p => p.IsDefined(typeof(KeyAttribute))) ?? plain.Find(p => p.Name == "Id" || p.Name == p.DeclaringType!.Name + "Id");
        return key is null ? null : new(type.Name, key.Name, plain.ToDictionary(p => p.Name, p => p.PropertyType, StringComparer.Ordinal));
    }

    /// <summary>The table of a shipped model, or one no model holds; null for one without a key of one column.</summary>
    public static EntityRegistration? Of(NamedTable table) => table.Key is not { } key ? null
        : new(table.Name, key, table.Columns.Concat(table.Base?.Columns ?? new Dictionary<string, Type>()).DistinctBy(c => c.Key)
            .ToDictionary(StringComparer.Ordinal));
}

/// <summary>The tables a feed, an import or an adoption may name, with the write rights of the <c>entities</c> of the permission sets. The program starts with
/// the rights it ships and takes the published ones at every start and publish (<see cref="ReadAsync"/>).</summary>
public sealed class EntityCatalog(IEnumerable<EntityRegistration>? entities = null)
{
    private const string Section = "entities";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("permission-set.entity");

    /// <summary>Every table a definition may name, without the rights.</summary>
    internal static IReadOnlyDictionary<string, EntityRegistration> Tables => AllTables.Value;

    private static readonly OfSeeds<IReadOnlyDictionary<string, EntityRegistration>> AllTables = new(() => typeof(PEMSDbContext).GetProperties()
        .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
        .Select(p => EntityRegistration.Of(p.PropertyType.GetGenericArguments()[0])).Concat(NamedTable.WithoutClass.Values.Select(EntityRegistration.Of))
        .OfType<EntityRegistration>().DistinctBy(t => t.Name).ToDictionary(t => t.Name, StringComparer.Ordinal));

    private static readonly OfSeeds<IReadOnlyDictionary<string, EntityRegistration>> Shipped = new(() => With(InstalledSeeds.OfKind("permission-set").Select(d => d.PayloadJson), []));

    private volatile IReadOnlyDictionary<string, EntityRegistration> _entities = (entities ?? []).ToDictionary(e => e.Name, StringComparer.Ordinal);

    public EntityRegistration? Get(string? name) => name is null ? null : _entities.GetValueOrDefault(name);
    public IEnumerable<string> Names => _entities.Keys;

    /// <summary>Every table of the application, with the rights the program ships.</summary>
    public static EntityCatalog Default() => new(Shipped.Value.Values);

    /// <summary>Takes the rights of the published permission sets; returns what is wrong with them. A wrong row gives no right.</summary>
    public async Task<IReadOnlyList<string>> ReadAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        _entities = With((await store.ListPublishedAsync("permission-set", ct: ct)).Select(set => set.PayloadJson), errors);
        return errors.Select(e => $"permission sets: {e.Pointer}: {e.Message}").ToList();
    }

    /// <summary>What is wrong with the entities of one permission set.</summary>
    public static void Check(JsonObject set, List<DefinitionFieldError> errors) => Rights(set, errors);

    private static Dictionary<string, EntityRegistration> With(IEnumerable<string> sets, List<DefinitionFieldError> errors)
    {
        var tables = new Dictionary<string, EntityRegistration>(Tables, StringComparer.Ordinal);
        foreach (var table in sets.SelectMany(set => Rights(JsonNode.Parse(set) as JsonObject, errors)))
        {
            if (tables[table.Name].IsWritten) errors.Overlap($"/{Section}/{table.Name}", $"The rights of '{table.Name}' are given twice; the last ones hold.");
            tables[table.Name] = table;
        }
        return tables;
    }

    private static List<EntityRegistration> Rights(JsonObject? set, List<DefinitionFieldError> errors)
    {
        errors.Expect(set?[Section], rows => rows is JsonObject, "/" + Section, "entities is an object: a table to who writes which of its fields.");
        var found = new List<EntityRegistration>();
        foreach (var (name, node) in set?[Section] as JsonObject ?? [])
            if (Right(name, node, errors) is { } right) found.Add(right);
        return found;
    }

    private static EntityRegistration? Right(string name, JsonNode? node, List<DefinitionFieldError> errors)
    {
        var at = $"/{Section}/{name}";
        if (Tables.GetValueOrDefault(name) is not { } table)
            { errors.Add(new(at, "unknown-entity", "Def_Err_UnknownEntity", $"'{name}' is not a table of the application.")); return null; }
        if (Owner(name) is { } owner)
            { errors.Add(DefinitionFieldError.Told(at, "owned-table", "Def_Err_Type", InBoth("access.tablesOfFixedModel", $"{name} ({owner})"))); return null; }
        if (node is not JsonObject row) { errors.WrongType(at, "The rights of a table are an object: create, edit, roles, fields."); return null; }
        var before = errors.Count;
        errors.ExpectOnly(row, Inputs, at, "a right of a table");
        foreach (var right in new[] { "create", "edit" })
            errors.Expect(row[right], n => !string.IsNullOrWhiteSpace(Str(n)), $"{at}/{right}", $"{right} is the name of a permission.");
        errors.Expect(row["roles"], AreNames, $"{at}/roles", "roles is a list of role names.");
        if (!AreNames(row["fields"]) || !EntityJson.Names(row["fields"]).All(table.Columns.ContainsKey))
            errors.UnknownField($"{at}/fields", $"fields is a list of fields of '{name}'; a secret one is never written.");
        return errors.Count > before ? null : table with
        {
            CreatePermission = Str(row["create"]), EditPermission = Str(row["edit"]),
            WriteRoles = row["roles"] is null ? null : EntityJson.Names(row["roles"]),
            Writable = EntityJson.Names(row["fields"]).ToHashSet(StringComparer.Ordinal),
        };
    }

    // the model with fixed access that keeps the table (users, roles, rights): a permission set gives nobody a right on it
    private static string? Owner(string name)
    {
        for (var table = RecordWhere.Model is { } model ? NamedTable.Of(model, name) : NamedTable.WithoutClass.GetValueOrDefault(name); table is not null;
             table = table.Base)
            if (FixedModels.Shipped.OwnerOf(table.Schema, table.Table) is { } owner) return owner;
        return null;
    }

    // a slip (an empty list, a number among the names) is refused, so it never leaves a check out
    private static bool AreNames(JsonNode? node) => node is JsonArray { Count: > 0 } list && list.All(n => !string.IsNullOrWhiteSpace(Str(n)));

    internal static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
