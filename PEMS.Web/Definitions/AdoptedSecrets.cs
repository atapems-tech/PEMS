using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// no model adopts a secret column (<see cref="SecretColumns"/>), whatever its definition says: not as a field, a system column, the key, a value map, a
/// reference, nor in a side row or a link list. Asked twice: when a definition is checked, so it is not published, and when the table of a model is registered
/// at start, so a stored one is not read.
/// </summary>
public static class AdoptedSecrets
{
    /// <summary>The definition check; nothing without the database <paramref name="model"/> (a check outside the application).</summary>
    public static void Check(JsonNode? adopt, EntityCatalog catalog, IModel? model, List<DefinitionFieldError> errors)
    {
        if (model is null || ModelAdoption.Parse(adopt) is not { } parsed || Of(parsed, catalog, model) is not { Count: > 0 } found) return;
        var names = string.Join(", ", found);
        errors.Add(new("/adopt", "secret-column", "Def_Err_Type",
            $"A model cannot adopt a secret column: {names}.", $"مدل نمی‌تواند ستونِ محرمانه را بپذیرد: {names}."));
    }

    /// <summary>The secret columns an adoption names, as <c>table.column</c>.</summary>
    public static IReadOnlyList<string> Of(ModelAdoption adopt, EntityCatalog catalog, IModel model)
    {
        string?[] own = [.. adopt.Columns.Values, .. adopt.System.Values, .. adopt.Values.Values.Select(v => v.Column),
            .. adopt.References.Values.SelectMany(r => new[] { r.Id, r.Type })];
        var found = adopt.Store is { } store
            ? Plain(model, store.Schema, store.Name, [.. own, store.Key]).Concat(store.Base is { } b ? Plain(model, b.Schema, b.Name, [.. own, b.Key]) : [])
            : Mapped(catalog.Get(adopt.Entity) is { } entity ? model.FindEntityType(entity.ClrType) : null, own);
        foreach (var child in adopt.Children.Values)
            found = found.Concat(Side(model, child.Table, child.Child, [child.Key, child.Column, child.RowKeyColumn, .. child.Where.Keys, .. child.New.Keys]));
        foreach (var list in adopt.Links.Values)
            found = found.Concat(Side(model, list.Table, list.Links, [list.Key, list.Value, list.Order, list.Text, .. list.Set.Keys, .. list.Where.Keys]));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether the property or column <paramref name="name"/> of the adopted table is a secret one: the audit log shows that it changed, never a
    /// value.</summary>
    public static bool Has(ModelAdoption? adopt, IModel? model, string name)
        => adopt is not null && model is not null && (adopt.Store is { } store
            ? Plain(model, store.Schema, store.Name, [name]).Concat(store.Base is { } b ? Plain(model, b.Schema, b.Name, [name]) : [])
            : Mapped(model.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == adopt.Entity), [name])).Any();

    /// <summary>Every table an adoption reads or writes: its own, its base, its side rows and its link lists. An entity is resolved by
    /// <paramref name="model"/>; without it only named tables are told.</summary>
    public static IEnumerable<(string? Schema, string Table)> Tables(ModelAdoption adopt, EntityCatalog catalog, IModel? model)
    {
        var found = adopt.Store is { } store ? new List<(string?, string)> { (store.Schema, store.Name) }
            : Of(catalog.Get(adopt.Entity)?.ClrType).Concat(Of(catalog.Get(adopt.Base)?.ClrType)).ToList();
        if (adopt.Store?.Base is { } b) found.Add((b.Schema, b.Name));
        foreach (var (table, entity) in adopt.Children.Values.Select(c => (c.Table, c.Child)).Concat(adopt.Links.Values.Select(l => (l.Table, l.Links))))
            found.AddRange(table is null ? Named(entity) : [(null, table)]);
        return found;

        IEnumerable<(string?, string)> Of(Type? type) => type is null ? [] : Mapping(model?.FindEntityType(type));
        IEnumerable<(string?, string)> Named(string entity)
            => Mapping(model?.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == entity && t.GetTableName() is not null));
        static IEnumerable<(string?, string)> Mapping(IEntityType? type) => type?.GetTableName() is { } table ? [(type.GetSchema(), table)] : [];
    }

    private static IEnumerable<string> Side(IModel model, string? table, string entity, string?[] names)
        => table is not null ? Plain(model, "dbo", table, names)
            : Mapped(model.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == entity && t.GetTableName() is not null), names);

    private static IEnumerable<string> Plain(IModel model, string schema, string table, string?[] names)
        => names.OfType<string>().Where(n => SecretColumns.Contains(model, schema, table, n)).Select(n => $"{table}.{n}");

    private static IEnumerable<string> Mapped(IEntityType? type, string?[] names)
        => names.OfType<string>().Where(n => type?.FindProperty(n)?.IsSecret() == true).Select(n => $"{type!.ClrType.Name}.{n}");
}
