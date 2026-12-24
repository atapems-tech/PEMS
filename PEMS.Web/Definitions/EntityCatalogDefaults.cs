using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1348: the entities a source, lookup or action may use, from the <c>entities</c> of the shipped permission sets (section <c>permissions</c> of a module): the key, the permissions and roles, each
/// field as <c>read</c>, <c>write</c> or <c>read-write</c>, narrow read <c>grants</c> and the <c>rows</c> a user sees. Read from the package of the application and never from a stored definition, so a
/// change in the studio opens no data. A wrong row stops the start, as a wrong registration in code does.
/// </summary>
internal static class EntityCatalogDefaults
{
    private const string Section = "entities";

    /// <summary>The tables of the database context by entity name (<c>IdentityUserRole</c> without its type arguments).</summary>
    private static readonly IReadOnlyDictionary<string, Type> Types = typeof(PEMSDbContext).GetProperties()
        .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
        .Select(p => p.PropertyType.GetGenericArguments()[0]).ToDictionary(t => t.Name.Split('`')[0], StringComparer.Ordinal);

    private static readonly Lazy<IReadOnlyList<string>> Sets = new(() => ShippedDefinitionFiles
        .OfKind(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), "permission-set")
        .Select(d => d.PayloadJson).Where(json => JsonNode.Parse(json)![Section] is not null).ToList());

    public static EntityCatalog Build()
    {
        var catalog = new EntityCatalog();
        foreach (var set in Sets.Value)
            foreach (var (name, row) in JsonNode.Parse(set)![Section]!.AsObject()) Add(catalog, name, row);
        return catalog.Names.Count > 0 ? catalog : throw new InvalidOperationException("The package ships no entities (definitions-system, permission sets).");
    }

    /// <summary>What is wrong with the entities of one permission set.</summary>
    public static void Check(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Section] is not { } node) return;
        if (node is not JsonObject entities) { errors.Add(new("/" + Section, "wrong-type", "Def_Err_Type", "entities is an object: entity name to its access.")); return; }
        var catalog = new EntityCatalog();
        foreach (var (name, row) in entities)
        {
            try { Add(catalog, name, row); }
            catch (InvalidOperationException wrong) { errors.Add(new($"/{Section}/{name}", "invalid-entity", "Def_Err_Type", wrong.Message)); }
        }
    }

    private static void Add(EntityCatalog catalog, string name, JsonNode? row)
    {
        if (catalog.Get(name) is not null) throw new InvalidOperationException($"The entity '{name}' is given twice.");
        typeof(EntityCatalogDefaults).GetMethod(nameof(AddEntity), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(TypeOf(name))
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [catalog, Known(row, CatalogInputs.Of("permission-set.entity"))], null);
    }

    private static void AddEntity<T>(EntityCatalog catalog, JsonObject row) where T : class => catalog.Add<T>(Need(row, "key"), e =>
    {
        if (row["permissions"] is { } permissions)
        {
            var p = Known(permissions, CatalogInputs.Of("permission-set.entity.permissions"));
            e.Read(Word(p, "read")).Create(Word(p, "create")).Edit(Word(p, "edit")).Delete(Word(p, "delete"));
        }
        if (row["roles"] is { } roles)
        {
            var r = Known(roles, CatalogInputs.Of("permission-set.entity.roles"));
            e.Roles(Names(r, "read"), Names(r, "write"));
        }
        foreach (var (field, use) in row["fields"] as JsonObject ?? [])
        {
            var word = EntityJson.Str(use);
            if (word is not ("read" or "write" or "read-write")) throw new InvalidOperationException($"{typeof(T).Name}: the field '{field}' is read, write or read-write.");
            if (word != "write") e.Readable(field);
            if (word != "read") e.Writable(field);
        }
        foreach (var item in row["grants"] as JsonArray ?? [])
        {
            var grant = Known(item, CatalogInputs.Of("permission-set.entity.grant"));
            var fields = Names(grant, "fields") ?? [];
            var holders = Names(grant, "roles");
            if ((holders is null) == (grant["permission"] is null)) throw new InvalidOperationException($"{typeof(T).Name}: a grant names a permission or roles.");
            if (holders is null) e.ReadFields(Need(grant, "permission"), fields); else e.ReadFieldsForRoles(holders, fields);
        }
        if (row["rows"] is { } rows)
        {
            var scope = Known(rows, CatalogInputs.Of("permission-set.entity.rows"));
            e.Rows(s => { AddRules(s, scope["any"]); s.Bypass(Names(scope, "bypass") ?? []); });
        }
        // the identity framework finds a role by its normalized name: a new role needs it whatever the form sends
        if (typeof(T) == typeof(ApplicationRole)) e.BeforeCreate(x => { var role = (ApplicationRole)(object)x; role.NormalizedName = role.Name?.ToUpperInvariant(); role.ConcurrencyStamp = Guid.NewGuid().ToString(); });
    });

    /// <summary>The rules of a row scope: <c>owner</c> (the field holds the user's id), <c>member</c> (a row of that entity with the same <c>on</c> holds the user or employee), <c>where</c>, <c>any</c>, <c>all</c>.</summary>
    private static void AddRules(EntityRowScopeBuilder scope, JsonNode? rules)
    {
        if (rules is not JsonArray { Count: > 0 } list) throw new InvalidOperationException("The rows of an entity are a list of rules.");
        foreach (var item in list)
        {
            var rule = Known(item, CatalogInputs.Of("permission-set.entity.rule"));
            if (rule["any"] is { } any) scope.Any(g => AddRules(g, any));
            else if (rule["all"] is { } all) scope.All(g => AddRules(g, all));
            else if (rule["where"] is { } where) scope.Where(where.ToJsonString());
            else if (rule["owner"] is not null) scope.Owner(Need(rule, "owner"));
            else
            {
                var (on, user) = (Need(rule, "on"), EntityJson.Str(rule["user"]));
                scope.Rule(new EntityMemberRule(on, TypeOf(Need(rule, "member")), on, user ?? Need(rule, "employee"), user is null ? EntityUserKey.EmployeeId : EntityUserKey.UserId));
            }
        }
    }

    private static Type TypeOf(string name) => Types.GetValueOrDefault(name) ?? throw new InvalidOperationException($"'{name}' is not a table of the application.");

    private static string Need(JsonObject node, string name) => EntityJson.Str(node[name]) is { Length: > 0 } word ? word : throw new InvalidOperationException($"'{name}' is required.");

    /// <summary>A name, null when it is not given; anything else than a name is refused, so a slip never leaves a permission out.</summary>
    private static string? Word(JsonObject node, string name) => node[name] is null ? null : Need(node, name);

    /// <summary>The names of a list, null when it is not given; a list with anything else than names is refused, so a slip never leaves a role check out.</summary>
    private static string[]? Names(JsonObject node, string name) => node[name] switch
    {
        null => null,
        JsonArray { Count: > 0 } list when list.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x))) => list.Select(x => EntityJson.Str(x)!).ToArray(),
        _ => throw new InvalidOperationException($"'{name}' is a list of names."),
    };

    private static JsonObject Known(JsonNode? node, CatalogInputs inputs)
    {
        if (node is not JsonObject found) throw new InvalidOperationException($"{inputs.Key} is an object.");
        return inputs.Unknown(found).FirstOrDefault() is { } unknown ? throw new InvalidOperationException($"'{unknown}' is not a property of {inputs.Key}.") : found;
    }
}
