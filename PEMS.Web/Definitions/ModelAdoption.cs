using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (E1-A9 part b, A7): a model may adopt the dbo table of a platform entity instead of having a table of its own:
//   { "adopt": { "entity": "Order", "columns": { "title": "Title", "order-date": "OrderDate" },
//                "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
//     "fields": [ { "slug": "title", "type": "text", ... }, { "slug": "order-date", "type": "date", ... } ] }
// The entity must be in the EntityCatalog; its table and the columns of the named properties come from the EF metadata at start (Register), never from free text. The schema applier
// plans no DDL for it (ModelSchemaPlanner). Every record path reads it through RecordSql (Quoted, Column, Sys) as it reads any model: id is the entity's key, each field and each
// mapped system column is the property's column. A model maps is-active and created-at (the derived list reads them); a writable one (write: true) maps every system column, and
// may not adopt an entity the catalog itself writes (one writer per table). A read-only adoption refuses every write (RecordWrites.ReadOnly).
// SCRUM-1302 (A8): a reference field may map to the entity's two columns, its key column and (where the entity has one) its type or module column with the value each target holds:
//   "columns": { "related": { "id": "RelatedId", "type": "RelatedType", "types": { "entity:Letter": "Letter", "sales.order": "Order" } } }
// A read composes the value target/id from them (a type value no target names reads empty); a write splits it into the two columns. With one target the type column may be left out.
// SCRUM-1323 (G-WA, writable adoption of a table without every system column): a writable adoption names every system column, each mapped to a property or to null when the table has no such
// column ("system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": null, "updated-by": "ModifiedBy" }); is-active and created-at are always
// properties. A write stamps only the columns the table has (HasSystem, Stamp). A field may keep the values the entity stores (its services and readers keep reading them) while the model
// sees its own slugs: "columns": { "status": { "column": "Status", "values": { "under-review": "UnderReview", ... } } }. A read gives the slug of a listed stored value (an unlisted one as
// stored); a write stores the listed value of a slug (an unlisted one as given).
// SCRUM-1250 (wave 2, P2): is-active and created-at may be mapped to null too, for a table that has no such column: the model then reads a constant (active; no creation time), is never
// switched off (no toggle, no deactivating delete) and an insert leaves the columns out. A name left out is still refused: the definition says what the table lacks.
// SCRUM-1250 (wave 2, P1): "base": "Document" adopts an entity mapped over two tables (table per type): the model reads one view [module].[model] over the child and the base table
// (ViewSql, made at start) and every write goes to the real table that owns each column (Parts, Owner; RecordAudit.UpdateAsync, RecordWrites.InsertAsync, RecordAudit.DeleteAsync).
// SCRUM-1250 (wave 2, P3): a field may live in a side table, in the one row picked by fixed values: "columns": { "title": { "child": "ArticleTranslation", "key": "ArticleId",
// "where": { "LanguageCode": "en" }, "column": "Title" } }. It reads as a sub-select and is written after the record's own row (RecordSideRows).
// SCRUM-1250 (wave 2, P4): a text field may be the list of the ids a join table links the record to: "columns": { "related": { "links": "RelatedArticle", "key": "ArticleId",
// "value": "RelatedArticleId", "exceptSelf": true, "set": { } } }. It reads as "3,7,12" (ascending) and a write replaces the record's link rows (RecordSideRows).
// SCRUM-1069: with "text" the rows are named texts, not ids: { "links": "PartProperty", "key": "PartId", "value": "Name", "text": "Value", "order": "Place", "separator": " = ",
// "always": { "name": "SUMMARY", "text": " " } } reads as one line per row, "SUMMARY = ...", and a write replaces the rows by the lines (a name once, in any case; always: the row a list always has).
// SCRUM-1250 (wave 2f, E0): a model may adopt a table without any CLR entity: "adopt": { "entity": "Order", "table": { "name": "Orders", "key": "OrderId" }, "columns": { "key": "Key" } }.
// The table, its key and the columns are the definition's own names (identifiers, bracketed at start; never free SQL); "entity" is then only the label of the audit trail and need not be in the
// catalog. A table-per-type table names its base: "table": { "name": "Invoices", "key": "DocumentId", "base": { "name": "Documents", "key": "DocumentId", "columns": [ "Title", "Status" ] } }, the
// base columns being the ones the base table owns (the model reads the view over both, as with "base" of an entity). No EF entity, no catalog row, no configuration, no DbSet is needed, so the
// class can be deleted from the model (an empty "forget" migration keeps the tables).
// SCRUM-1418: a field with no entry in "columns" has a column of its own in that table, [x-slug] (IsOwn, OwnColumns), which the schema applier adds. It is read and written as any mapped column. Until the
// table has it, it reads empty and takes no value (Waits).

/// <summary>The <c>adopt</c> of a model: the catalog entity, its field and system columns (slug to property), and whether the record engine may write it.</summary>
public sealed record ModelAdoption(string Entity, IReadOnlyDictionary<string, string> Columns, IReadOnlyDictionary<string, string> System, bool Write)
{
    /// <summary>The adoption of a valid <c>adopt</c> node; null when the model has none.</summary>
    public static ModelAdoption? Parse(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var store = AdoptedStore.Parse(o["table"]);   // SCRUM-1250 (wave 2f): a table named by the definition
        if ((EntityJson.Str(o["entity"]) ?? store?.Name) is not { } entity) return null;
        static Dictionary<string, string> Map(JsonNode? n) => (n as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null)
            .ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal);
        var references = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Reference: AdoptedReference.Parse(p.Value))).Where(p => p.Reference is not null)
            .ToDictionary(p => p.Key, p => p.Reference!, StringComparer.Ordinal);   // SCRUM-1302 (A8)
        var values = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Values: AdoptedValues.Parse(p.Value))).Where(p => p.Values is not null)
            .ToDictionary(p => p.Key, p => p.Values!, StringComparer.Ordinal);   // SCRUM-1323 (G-WA)
        var children = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Child: AdoptedChild.Parse(p.Value))).Where(p => p.Child is not null)
            .ToDictionary(p => p.Key, p => p.Child!, StringComparer.Ordinal);   // SCRUM-1250 (P3)
        var links = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Links: AdoptedLinks.Parse(p.Value))).Where(p => p.Links is not null)
            .ToDictionary(p => p.Key, p => p.Links!, StringComparer.Ordinal);   // SCRUM-1250 (P4)
        return new ModelAdoption(entity, Map(o["columns"]), Map(o["system"]), o["write"] is JsonValue w && w.TryGetValue<bool>(out var write) && write)
        {
            Named = (o["columns"] as JsonObject ?? []).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
            References = references, Values = values, Children = children, Links = links, Store = store,
            Base = EntityJson.Str(o["base"]),   // SCRUM-1250 (P1)
            Absent = (o["system"] as JsonObject ?? []).Where(p => p.Value is null).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),   // SCRUM-1250 (P2)
        };
    }

    /// <summary>SCRUM-1418: every field <c>columns</c> has an entry for, also one that is not well formed (it is refused, never taken for a field without an entry).</summary>
    public IReadOnlySet<string> Named { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1418: the adoption with the old columns of the fields whose type changed (<see cref="FieldChange"/>) as they were mapped before; null when no field left its column.</summary>
    public ModelAdoption? Earlier { get; init; }

    /// <summary>SCRUM-1418: whether the field is none of the old table's columns, so it has a column of its own there (<see cref="ModelSql.OwnColumn"/>).</summary>
    public bool IsOwn(string field) => !Named.Contains(field) && !Columns.ContainsKey(field) && !Values.ContainsKey(field) && !References.ContainsKey(field) && !IsSide(field);

    /// <summary>SCRUM-1250 (wave 2f): the table the definition names (no CLR entity); null for an adoption of a catalog entity.</summary>
    public AdoptedStore? Store { get; init; }

    /// <summary>SCRUM-1250 (P1): the mapped base entity of a table-per-type <see cref="Entity"/> (its base table holds part of the columns); null for an entity on one table.</summary>
    public string? Base { get; init; }

    /// <summary>SCRUM-1250 (P2): the system slugs mapped to null: the table has no such column.</summary>
    public IReadOnlySet<string> Absent { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P3): the fields stored in a row of a side table, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedChild> Children { get; init; } = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P4): the fields that list the ids a join table links the record to, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedLinks> Links { get; init; } = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P3, P4): whether the field is stored outside the record's own row (a side row or link rows), so the record's INSERT and UPDATE leave it out.</summary>
    public bool IsSide(string field) => Children.ContainsKey(field) || Links.ContainsKey(field);

    /// <summary>SCRUM-1323 (G-WA): the fields that keep the entity's stored values, slug to their map (a property name and slug to stored value).</summary>
    public IReadOnlyDictionary<string, AdoptedValues> Values { get; init; } = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);

    /// <summary>SCRUM-1302 (A8): the reference fields mapped to two columns of the entity, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedReference> References { get; init; } = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
}

/// <summary>
/// SCRUM-1250 (wave 2f): the table of a table-only adoption, as the definition names it: <see cref="Schema"/> (default dbo), <see cref="Name"/>, <see cref="Key"/>, and for a table-per-type table its
/// <see cref="Base"/> (the base table, its key and the columns it owns).
/// </summary>
public sealed record AdoptedStore(string Schema, string Name, string Key, AdoptedBaseStore? Base)
{
    /// <summary>A safe SQL identifier: a letter first, then letters, digits and underscore (never free text).</summary>
    public static bool IsIdentifier(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    /// <summary>The store of a <c>table</c> node; null when the node is not an object with a name and a key.</summary>
    public static AdoptedStore? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || EntityJson.Str(o["name"]) is not { } name || EntityJson.Str(o["key"]) is not { } key) return null;
        AdoptedBaseStore? baseStore = null;
        if (o["base"] is JsonObject b && EntityJson.Str(b["name"]) is { } baseName && EntityJson.Str(b["key"]) is { } baseKey)
            baseStore = new AdoptedBaseStore(EntityJson.Str(b["schema"]) ?? "dbo", baseName, baseKey, (b["columns"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToHashSet(StringComparer.Ordinal));
        return new AdoptedStore(EntityJson.Str(o["schema"]) ?? "dbo", name, key, baseStore);
    }
}

/// <summary>SCRUM-1250 (wave 2f): the base table of a table-per-type store: its schema, name, key and the columns (names) it owns.</summary>
public sealed record AdoptedBaseStore(string Schema, string Name, string Key, IReadOnlySet<string> Columns);

/// <summary>
/// SCRUM-1302 (A8): the two columns of a reference field on an adopted table: <see cref="Id"/> the key, <see cref="Type"/> the type (or module) column (null: the field has one target and
/// the entity no such column), and <see cref="Types"/> the value the type column holds for each target. In <see cref="ModelAdoption"/> they are property names, in <see cref="AdoptedTable"/>
/// bracketed columns.
/// </summary>
public sealed record AdoptedReference(string Id, string? Type, IReadOnlyDictionary<string, string> Types)
{
    /// <summary>The map of a reference column entry <c>{ id, type, types }</c>; null when it is not one (a plain column name).</summary>
    public static AdoptedReference? Parse(JsonNode? node)
        => node is JsonObject o && EntityJson.Str(o["id"]) is { } id
            ? new AdoptedReference(id, EntityJson.Str(o["type"]), (o["types"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal))
            : null;
}

/// <summary>
/// SCRUM-1323 (G-WA): a field on one column of the entity whose stored values differ from the model's (an EF status column the services and readers keep reading): <see cref="Column"/> the
/// property (in <see cref="ModelAdoption"/>) or the bracketed column (in <see cref="AdoptedTable"/>), <see cref="Values"/> each slug to the value the column stores for it.
/// </summary>
public sealed record AdoptedValues(string Column, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>SCRUM-1350: what the column stores for no value, for a text column that takes no NULL (<c>"empty": ""</c>, the empty text its old writers stored); null stores NULL.</summary>
    public string? Empty { get; init; }

    /// <summary>The map of a column entry <c>{ column, values, empty }</c>; null when it is not one.</summary>
    public static AdoptedValues? Parse(JsonNode? node)
        => node is JsonObject o && EntityJson.Str(o["column"]) is { } column && o["child"] is null   // SCRUM-1250 (P3): { child, ... column } is a side row, not a value map
            ? new AdoptedValues(column, (o["values"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal))
                { Empty = o["empty"] is JsonValue none && none.TryGetValue<string>(out var text) ? text : null }
            : null;

    /// <summary>The value stored for <paramref name="value"/>: the listed stored value of a slug, <see cref="Empty"/> for none, anything else as given.</summary>
    public object? Stored(object? value) => value is null or DBNull ? Empty ?? value : value is string slug && Values.TryGetValue(slug, out var stored) ? stored : value;
}

/// <summary>
/// SCRUM-1250 (P3): a field stored in one row of a side table: <see cref="Child"/> the entity (in <see cref="ModelAdoption"/>) or its bracketed table (in <see cref="AdoptedTable"/>),
/// <see cref="Key"/> its property (column) holding the record's id, <see cref="Where"/> the fixed values that pick the one row, <see cref="Column"/> the property (column) read and written.
/// Resolved, <see cref="Entity"/> is the entity's name (the audit rows) and <see cref="RowKey"/> the side row's own key column (null without a single one).
/// </summary>
public sealed record AdoptedChild(string Child, string Key, IReadOnlyDictionary<string, string> Where, string Column)
{
    public string Entity { get; init; } = "";
    public string? RowKey { get; init; }

    /// <summary>SCRUM-1250 (wave 2f): the plain table the side row lives in (no EF entity); null: <see cref="Child"/> is a mapped entity. With it <see cref="Key"/>, <see cref="Where"/> and <see cref="Column"/> are plain column names.</summary>
    public string? Table { get; init; }

    /// <summary>SCRUM-1250 (wave 2f): with <see cref="Table"/>, the column that is the side row's own key (read back for the audit row).</summary>
    public string? RowKeyColumn { get; init; }

    /// <summary>SCRUM-1250 (wave 2f): with <see cref="Table"/>, the fixed values of the other required columns of a new side row; the text <c>{now}</c> is the time of the write.</summary>
    public IReadOnlyDictionary<string, string> New { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Resolved: the other required columns of a new side row with the values a new entity has (its own defaults; an unset time is now), bracketed column to value.</summary>
    public Func<IReadOnlyList<(string Column, object? Value)>> Defaults { get; init; } = () => [];

    /// <summary>The map of a column entry <c>{ child, key, where, column }</c>; null when it is not one.</summary>
    public static AdoptedChild? Parse(JsonNode? node)
        => node is JsonObject o && EntityJson.Str(o["child"]) is { } child && EntityJson.Str(o["key"]) is { } key && EntityJson.Str(o["column"]) is { } column
            ? new AdoptedChild(child, key, (o["where"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal), column)
            {
                Table = EntityJson.Str(o["table"]), RowKeyColumn = EntityJson.Str(o["rowKey"]),
                New = (o["new"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal),
            }
            : null;

    /// <summary>The side row the field lives in: fields with the same child, key and fixed values share one row.</summary>
    public string Row => Child + "|" + Key + "|" + string.Join("|", Where.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => w.Key + "=" + w.Value));
}

/// <summary>
/// SCRUM-1250 (P4): a field that lists the ids a join table links the record to: <see cref="Links"/> the entity (its bracketed table once resolved), <see cref="Key"/> the property (column)
/// with the record's id, <see cref="Value"/> the one with the linked id, <see cref="ExceptSelf"/> drops the record's own id, <see cref="Set"/> the fixed values of other columns of a new row.
/// </summary>
public sealed record AdoptedLinks(string Links, string Key, string Value, bool ExceptSelf, IReadOnlyDictionary<string, string> Set)
{
    /// <summary>SCRUM-1250 (wave 2f): the plain join table (no EF entity); null: <see cref="Links"/> is a mapped entity. With it <see cref="Key"/>, <see cref="Value"/> and <see cref="Set"/> are plain column names.</summary>
    public string? Table { get; init; }

    /// <summary>SCRUM-1067: the property (column) that keeps the place of a linked id in the list, 1 for the first: the list is then read and written in its own order. Null: ascending ids.</summary>
    public string? Order { get; init; }

    /// <summary>SCRUM-1080: the fixed values (property, once resolved column, to value) that make a row of the join table one of this list, so several lists may share it (the To and the Cc of a letter): only such rows are read, replaced and added.</summary>
    public IReadOnlyDictionary<string, string> Where { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The conditions of <see cref="Where"/>, each after <paramref name="before"/>; empty without one.</summary>
    public string Only(string before, string alias = "") => string.Concat(Where.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => $" {before} {alias}{w.Key} = {ModelAdoptions.Literal(w.Value)}"));

    /// <summary>The values of a new row: <see cref="Set"/> and <see cref="Where"/>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fixed => Set.Where(s => !Where.ContainsKey(s.Key)).Concat(Where).OrderBy(w => w.Key, StringComparer.Ordinal).ToList();

    /// <summary>SCRUM-1069: the property (column) of the text beside the name <see cref="Value"/>: the list is then lines <c>name = text</c>. Null: a list of ids.</summary>
    public string? Text { get; init; }

    /// <summary>SCRUM-1069: what stands between the name and the text of a line.</summary>
    public string Separator { get; init; } = " = ";

    /// <summary>SCRUM-1069: the name of the line a list always has (first when it was not posted), and the text it takes when it is blank.</summary>
    public (string Name, string Text)? Always { get; init; }

    /// <summary>
    /// SCRUM-1069: the lines of a posted text: name and text, split at the separator's sign, trimmed, each name once (any case), in the posted order; the <see cref="Always"/> line has
    /// single spaces and its own text when blank. Pure.
    /// </summary>
    public IReadOnlyList<(string Name, string? Text)> Lines(object? posted)
    {
        var lines = new List<(string Name, string? Text)>();
        var sign = Separator.Trim();
        foreach (var line in (Convert.ToString(posted, CultureInfo.InvariantCulture) ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.IndexOf(sign, StringComparison.Ordinal);
            var name = (at < 0 ? line : line[..at]).Trim();
            if (name.Length == 0 || lines.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            lines.Add((name, at < 0 ? null : line[(at + sign.Length)..].Trim()));
        }
        if (Always is not { } always) return lines;
        var held = lines.FindIndex(l => string.Equals(l.Name, always.Name, StringComparison.OrdinalIgnoreCase));
        var text = held < 0 ? "" : string.Join(' ', (lines[held].Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        (string Name, string? Text) row = (always.Name, text.Length == 0 ? always.Text : text);
        if (held < 0) lines.Insert(0, row); else lines[held] = row;
        return lines;
    }

    /// <summary>SCRUM-1080: what the linked ids are, an entity of the catalog (<c>entity:Employee</c>), and the label of one; null: plain numbers (<see cref="RecordLinkTargets"/>).</summary>
    public string? Target { get; init; }

    public string? TargetLabel { get; init; }

    /// <summary>SCRUM-1080: the most ids a save may list; null = no limit.</summary>
    public int? Max { get; init; }

    /// <summary>The map of a column entry <c>{ links, key, value, exceptSelf, set, where, table, order, text, separator, always, target, targetLabel, max }</c>; null when it is not one.</summary>
    public static AdoptedLinks? Parse(JsonNode? node)
        => node is JsonObject o && EntityJson.Str(o["links"]) is { } links && EntityJson.Str(o["key"]) is { } key && EntityJson.Str(o["value"]) is { } value
            ? new AdoptedLinks(links, key, value, o["exceptSelf"] is JsonValue e && e.TryGetValue<bool>(out var except) && except,
                (o["set"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal)) { Table = EntityJson.Str(o["table"]), Order = EntityJson.Str(o["order"]),
                    Where = (o["where"] as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal),
                    Text = EntityJson.Str(o["text"]), Separator = EntityJson.Str(o["separator"]) ?? " = ",
                    Always = o["always"] is JsonObject a && EntityJson.Str(a["name"]) is { } name ? (name, EntityJson.Str(a["text"]) ?? "") : null,
                    Target = EntityJson.Str(o["target"]), TargetLabel = EntityJson.Str(o["targetLabel"]), Max = o["max"] is JsonValue m && m.TryGetValue<int>(out var max) ? max : null }
            : null;

    /// <summary>
    /// The ids a posted list holds: split on commas, trimmed, whole numbers above zero, each once, in ascending order (in the posted order when the list keeps one, <see cref="Order"/>), without <paramref name="self"/> when <see cref="ExceptSelf"/>.
    /// Anything else in the text is left out. Pure.
    /// </summary>
    public IReadOnlyList<int> Ids(object? posted, int self)
    {
        var ids = (Convert.ToString(posted, CultureInfo.InvariantCulture) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0 && !(ExceptSelf && n == self)).Distinct();
        return Order is null ? ids.Order().ToList() : ids.ToList();
    }
}

/// <summary>SCRUM-1250 (P1): the two real tables of a table-per-type adoption (bracketed, with schema) and their key columns (bracketed); the model's <see cref="AdoptedTable.Table"/> is the view over them.</summary>
public sealed record AdoptedParts(string Child, string Base, string Key, string BaseKey);

/// <summary>The resolved table of an adopted model: <c>[dbo].[Meetings]</c>, and the bracketed column of each slug it reads (id and the mapped system columns included).</summary>
public sealed record AdoptedTable(string Table, IReadOnlyDictionary<string, string> Columns)
{
    /// <summary>SCRUM-1250 (P2): the system slugs the table has no column for, and (SCRUM-1418) the fields whose own column is not there yet; <see cref="Columns"/> holds the constant each reads as.</summary>
    public IReadOnlySet<string> Constants { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P1): the real tables of a table-per-type adoption (<see cref="Table"/> is then the view that reads them); null for an entity on one table.</summary>
    public AdoptedParts? Parts { get; init; }

    /// <summary>SCRUM-1250 (P1): with <see cref="Parts"/>, the bracketed columns the base table owns (every other one is the child's).</summary>
    public IReadOnlySet<string> BaseColumns { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P3): the fields stored in a side row, slug to their resolved table and columns; <see cref="Columns"/> holds the sub-select that reads each one.</summary>
    public IReadOnlyDictionary<string, AdoptedChild> Children { get; init; } = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P4): the link-list fields, slug to their resolved table and columns; <see cref="Columns"/> holds the sub-select that reads each one as a comma list.</summary>
    public IReadOnlyDictionary<string, AdoptedLinks> Links { get; init; } = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);

    /// <summary>SCRUM-1302 (A8): the reference fields on two columns, slug to their bracketed columns; <see cref="Columns"/> holds the expression that reads each one as target/id.</summary>
    public IReadOnlyDictionary<string, AdoptedReference> References { get; init; } = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);

    /// <summary>SCRUM-1323 (G-WA): the fields that keep the entity's stored values, slug to their bracketed column and map; <see cref="Columns"/> holds the expression that reads each one as its slug.</summary>
    public IReadOnlyDictionary<string, AdoptedValues> Values { get; init; } = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);
}

public static class ModelAdoptions
{
    /// <summary>The system columns a model adopts by name (<c>id</c> is always the entity's key).</summary>
    public static readonly IReadOnlyList<string> SystemSlugs = ["is-active", "created-at", "created-by", "updated-at", "updated-by"];

    /// <summary>
    /// SCRUM-1311: the optional system column of the entity's row version (its concurrency token, a <c>byte[]</c> property such as <c>RowVersion</c>). When the adoption maps it, an update with
    /// an expected version checks that column; when it does not, the model offers no version and an update that names one is refused as stale.
    /// </summary>
    public const string VersionSlug = "row-version";

    /// <summary>The system columns every adoption maps: the derived list reads them.</summary>
    public static readonly IReadOnlyList<string> Required = ["is-active", "created-at"];

    private static readonly ConcurrentDictionary<string, AdoptedTable> Tables = new(StringComparer.Ordinal);

    /// <summary>The resolved table of the adopted model <paramref name="key"/> (<c>m.x</c>); null before <see cref="Register"/> resolved it at start.</summary>
    public static AdoptedTable? TableOf(string? key) => key is not null && Tables.TryGetValue(key, out var t) ? t : null;

    /// <summary>Records the resolved table of an adopted model (at start; a test sets one directly).</summary>
    public static void Set(string key, AdoptedTable table) => Tables[key] = table;

    /// <summary>SCRUM-1398: a model whose adoption is refused now reads nothing, also when an earlier version of it was registered.</summary>
    public static void Forget(string key) => Tables.TryRemove(key, out _);

    internal static string Literal(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>SCRUM-1250 (P2): what a system slug mapped to null reads as: every row is active, none has a creation time. A sub-select, so an ORDER BY may name it (SQL Server refuses a constant there).</summary>
    public static string ConstantSql(string slug) => slug == "is-active" ? "(SELECT CAST(1 AS bit))" : "(SELECT CAST(NULL AS datetime2))";

    /// <summary>SCRUM-1250 (P2): whether the model adopts a table without an active column (<c>"is-active": null</c>): no toggle, no deactivating delete, no write of is-active.</summary>
    public static bool LacksActive(RecordType type) => type.Adopt?.Absent.Contains("is-active") == true;

    /// <summary>SCRUM-1250 (P2): the refusal of switching off a record whose table has no active column.</summary>
    public static readonly TranslatableText NoActive = TranslatableText.Of(("en", "These records cannot be switched off: their table has no active column."), ("fa", "این رکوردها غیرفعال نمی‌شوند: جدول آن‌ها ستون فعال ندارد."));

    /// <summary>
    /// SCRUM-1250 (P3): the expression that reads a field of a side row. The inner select renames the side table's columns, so the unqualified <paramref name="parentKey"/> binds to the
    /// record's own table also under an alias.
    /// </summary>
    public static string ChildReadSql(AdoptedChild child, string parentKey)
    {
        var where = child.Where.OrderBy(w => w.Key, StringComparer.Ordinal).ToList();
        var inner = $"SELECT {child.Key} AS [k]{string.Concat(where.Select((w, i) => $", {w.Key} AS [w{i.ToString(CultureInfo.InvariantCulture)}]"))}, {child.Column} AS [v] FROM {child.Child}";
        return $"(SELECT TOP (1) c.[v] FROM ({inner}) c WHERE c.[k] = {parentKey}{string.Concat(where.Select((w, i) => $" AND c.[w{i.ToString(CultureInfo.InvariantCulture)}] = {Literal(w.Value)}"))})";
    }

    /// <summary>SCRUM-1250 (P4): the expression that reads the linked ids of a record as a comma list in ascending order (empty: null).</summary>
    public static string LinksReadSql(AdoptedLinks links, string parentKey)
        => links.Text is { } text   // SCRUM-1069: one line per row
            ? $"(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(max)) + {Literal(links.Separator)} + ISNULL(l.[t], N''), NCHAR(10)) WITHIN GROUP (ORDER BY {(links.Order is null ? "" : "l.[o], ")}l.[v]) FROM (SELECT {links.Key} AS [k], {links.Value} AS [v], {text} AS [t]{(links.Order is { } place ? $", {place} AS [o]" : "")} FROM {links.Links}{Filter(links)}) l WHERE l.[k] = {parentKey})"
            : $"(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(20)), N',') WITHIN GROUP (ORDER BY {(links.Order is null ? "" : "l.[o], ")}l.[v]) FROM (SELECT {links.Key} AS [k], {links.Value} AS [v]{(links.Order is { } order ? $", {order} AS [o]" : "")} FROM {links.Links}{Filter(links)}) l WHERE l.[k] = {parentKey})";

    // SCRUM-1080: the rows of this list only, when several lists share the join table
    private static string Filter(AdoptedLinks links) => links.Where.Count == 0 ? "" : " WHERE 1 = 1" + links.Only("AND");

    /// <summary>
    /// SCRUM-1250 (P1): the view a table-per-type adoption reads: the mapped columns of the child and of the base table (their names unchanged) and the key, joined on the key.
    /// <c>CREATE OR ALTER</c>, so a changed column map re-plans it at the next start.
    /// </summary>
    public static string ViewSql(AdoptedTable table) => $"CREATE OR ALTER VIEW {table.Table} AS {ViewSelect(table)}";

    /// <summary>The select of the view (<see cref="ViewSql"/>).</summary>
    internal static string ViewSelect(AdoptedTable table)
    {
        var parts = table.Parts ?? throw new ArgumentException("The table is not a table-per-type adoption.", nameof(table));
        var plain = new System.Text.RegularExpressions.Regex(@"\[(?:[^\]]|\]\])+\]");
        // every bracketed column a read or a write names: the plain columns, and the ones inside a reference or value-map expression
        var names = table.Columns.Where(c => !table.Children.ContainsKey(c.Key) && !table.Links.ContainsKey(c.Key) && !table.Constants.Contains(c.Key)).SelectMany(c => table.Values.GetValueOrDefault(c.Key) is { } mapped ? [mapped.Column] : plain.Matches(c.Value).Select(m => m.Value))
            .Append(parts.Key).Distinct(StringComparer.Ordinal).ToList();
        var selected = names.Select(n => n == parts.Key ? "c." + n : (table.BaseColumns.Contains(n) ? "b." : "c.") + n);
        return $"SELECT {string.Join(", ", selected)} FROM {parts.Child} c INNER JOIN {parts.Base} b ON b.{parts.BaseKey} = c.{parts.Key}";
    }

    /// <summary>
    /// SCRUM-1250 (P3): the required columns of a new row of <paramref name="side"/> (no null, no database default, not generated) with the values a new entity of its class has
    /// (the initial values its class gives; a time left unset is now), read at each write.
    /// </summary>
    private static Func<IReadOnlyList<(string Column, object? Value)>> NewRowDefaults(IEntityType side)
    {
        var sideStore = StoreObjectIdentifier.Table(side.GetTableName()!, side.GetSchema());
        var required = side.GetProperties().Where(p => !p.IsNullable && !p.IsPrimaryKey() && p.ValueGenerated == ValueGenerated.Never && p.PropertyInfo is not null
                && p.GetDefaultValueSql(sideStore) is null && !p.TryGetDefaultValue(sideStore, out _) && p.GetColumnName(sideStore) is not null)
            .Select(p => (Column: "[" + p.GetColumnName(sideStore)!.Replace("]", "]]") + "]", p.PropertyInfo)).ToList();
        if (required.Count == 0 || side.ClrType.GetConstructor(Type.EmptyTypes) is null) return () => [];
        return () =>
        {
            var fresh = Activator.CreateInstance(side.ClrType);
            return required.Select(r => (r.Column, r.PropertyInfo!.GetValue(fresh) switch { DateTime d when d == default => DateTime.Now, Enum e => (object?)e.ToString(), var v => v })).ToList();
        };
    }

    /// <summary>
    /// SCRUM-1302 (A8): the expression that reads a reference on two columns (<paramref name="columns"/>, bracketed) as <c>target/id</c>: with a type column, the target whose type value the
    /// row holds (none of <paramref name="targets"/>: empty); without one, the field's one target. An empty key reads empty.
    /// </summary>
    public static string ReadSql(AdoptedReference columns, IReadOnlyList<string> targets)
    {
        var id = $"CAST({columns.Id} AS nvarchar(20))";
        if (columns.Type is not { } typeColumn) return targets.Count == 0 ? "CAST(NULL AS nvarchar(160))" : $"({Literal(targets[0] + "/")} + {id})";
        var whens = targets.Where(columns.Types.ContainsKey).Select(t => $" WHEN {Literal(columns.Types[t])} THEN {Literal(t + "/")} + {id}").ToList();
        return whens.Count == 0 ? "CAST(NULL AS nvarchar(160))" : $"(CASE {typeColumn}{string.Concat(whens)} END)";
    }

    /// <summary>SCRUM-1302 (A8): the two columns a reference value <c>target/id</c> is written to: the key, and the type value of its target (empty for an empty or unlisted value).</summary>
    public static IReadOnlyList<(string Column, object? Value)> Split(AdoptedReference columns, object? value)
    {
        var parsed = ModelReferences.Parse(value as string);
        var written = new List<(string Column, object? Value)> { (columns.Id, parsed?.Id) };
        if (columns.Type is { } typeColumn) written.Add((typeColumn, parsed is { } r ? columns.Types.GetValueOrDefault(r.Target) : null));
        return written;
    }

    /// <summary>
    /// SCRUM-1302 (A8): the columns a write of the field <paramref name="name"/> sets, with their values: its own column, or the two columns of a reference on an adopted table; SCRUM-1323 (G-WA):
    /// the one column of a field that keeps the entity's stored values, with the stored value.
    /// </summary>
    public static IReadOnlyList<(string Column, object? Value)> WriteColumns(RecordType type, string name, object? value)
    {
        if (type.Adopt is { } adopt && adopt.IsSide(name)) return [];   // SCRUM-1250 (P3, P4): stored outside the record's own row (RecordSideRows writes it)
        if (type.Adopt is not null && TableOf(type.Key) is { } table)
        {
            if (table.Constants.Contains(name)) return [];   // SCRUM-1418: no column (yet)
            if (table.References.GetValueOrDefault(name) is { } reference) return Split(reference, value);
            if (table.Values.GetValueOrDefault(name) is { } stored) return new[] { (stored.Column, stored.Stored(value)) };
        }
        return new[] { (RecordSql.Column(type, name), value) };
    }

    /// <summary>SCRUM-1323 (G-WA): the one column a write of the field <paramref name="name"/> sets (not a reference on two columns), with its value as stored.</summary>
    public static (string Column, object? Value) WriteColumn(RecordType type, string name, object? value) => WriteColumns(type, name, value)[0];

    /// <summary>SCRUM-1418: whether the field's own column is not in the adopted table yet: it reads empty and a save that gives it a value is refused (<see cref="RecordWrites.CheckRequired"/>).</summary>
    public static bool Waits(RecordType type, string field) => type.Adopt?.IsOwn(field) == true && TableOf(type.Key)?.Constants.Contains(field) == true;

    /// <summary>SCRUM-1418: gives every field without an entry in <c>columns</c> its own column of <paramref name="table"/>; one that <paramref name="present"/> lacks (null: not asked) waits.</summary>
    private static void OwnColumns(RecordType type, ModelAdoption adopt, string table, IReadOnlySet<string>? present, Dictionary<string, string> columns, HashSet<string> constants)
    {
        foreach (var field in type.Fields.Where(f => adopt.IsOwn(f.Name)))
        {
            var column = "[" + ModelSql.OwnColumn(field.Name) + "]";
            columns[field.Name] = column;
            if (present?.Contains(table + "." + column) != false) continue;
            columns[field.Name] = $"(SELECT CAST(NULL AS {field.SqlType}))";
            constants.Add(field.Name);
        }
    }

    /// <summary>SCRUM-1350: what a shared stored value of the status field <paramref name="slug"/> needs to find the record's open task: the model and the record's key column; null for another field.</summary>
    private static (string Module, string Model, string Key)? FlowOf(RecordType type, string slug, IReadOnlyDictionary<string, string> columns)
        => type.Field(slug)?.Type == "status" && RecordSql.IsModelKey(type.Key, out var module, out var model) && columns.TryGetValue("id", out var key) ? (module, model, key) : null;

    /// <summary>SCRUM-1323 (G-WA): the expression that reads a column with a value map as the model's slugs: a listed stored value as its slug, any other as stored.</summary>
    public static string ValuesReadSql(string column, IReadOnlyDictionary<string, string> values)
        => ValuesReadSql(column, values, null);

    /// <summary>
    /// SCRUM-1350: the same where several slugs share one stored value (three phases of a flow stored as <c>Assigned</c>, so the readers of the table keep its values): the open task of the record
    /// (<c>[admin].[workflow-task]</c>, written at every entry into a status) says which of them it is in; without one it is the first listed. <paramref name="flow"/> names the model and the
    /// record's key column (null: a shared value reads as its first slug). The inner select renames the task's columns, so the key binds to the record's own table, as <see cref="ChildReadSql"/>.
    /// </summary>
    public static string ValuesReadSql(string column, IReadOnlyDictionary<string, string> values, (string Module, string Model, string Key)? flow)
    {
        if (values.Count == 0) return column;
        var whens = values.GroupBy(v => v.Value, StringComparer.Ordinal).Select(g =>
        {
            var slugs = g.Select(v => v.Key).ToList();
            if (slugs.Count == 1 || flow is not { } f) return $" WHEN {Literal(g.Key)} THEN {Literal(slugs[0])}";
            var open = $"SELECT [id] AS [i], [record] AS [r], [status] AS [s] FROM [admin].[workflow-task] WHERE [module] = {Literal(f.Module)} AND [model] = {Literal(f.Model)} AND [closed-at] IS NULL AND [status] IN ({string.Join(", ", slugs.Select(Literal))})";
            return $" WHEN {Literal(g.Key)} THEN COALESCE((SELECT TOP (1) t.[s] FROM ({open}) t WHERE t.[r] = {f.Key} ORDER BY t.[i] DESC), {Literal(slugs[0])})";
        });
        return $"(CASE {column}{string.Concat(whens)} ELSE {column} END)";
    }

    /// <summary>
    /// SCRUM-1323 (G-WA): whether the record has the system column the engine names <paramref name="name"/> (camel case, <see cref="RecordSql.SystemName"/>): a record type and a model with its own
    /// table have every one; an adopted model the ones it maps to a property (a writable one maps the ones its table lacks to null).
    /// </summary>
    public static bool HasSystem(RecordType type, string name)
        => type.Adopt is null || TableOf(type.Key) is { } table && table.Columns.ContainsKey(RecordSql.SystemName(type, name)) && !table.Constants.Contains(RecordSql.SystemName(type, name));   // SCRUM-1250 (P2): a constant is no column

    /// <summary>
    /// SCRUM-1250: the time of a stamp, as SQL: UTC on the engine's own tables; the local time of the application on an adopted table, as the EF services stamp it (<c>DateTime.Now</c>, not the
    /// clock of the database server, which may run in another time zone).
    /// </summary>
    public static string Now(RecordType type)
        => type.Adopt is null ? "SYSUTCDATETIME()" : $"CAST(N'{DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture)}' AS datetime2)";

    /// <summary>
    /// SCRUM-1323 (G-WA): the change stamp of an update, <c>, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0</c> with <paramref name="user"/> the parameter (or literal) of the user: only the
    /// columns the record has (<see cref="HasSystem"/>), so an adopted table without them is updated without them. Starts with a comma when not empty.
    /// </summary>
    public static string Stamp(RecordType type, string user)
        => (HasSystem(type, "updatedAtUtc") ? $", {RecordSql.Sys(type, "updatedAtUtc")} = {Now(type)}" : "") + (HasSystem(type, "updatedBy") ? $", {RecordSql.Sys(type, "updatedBy")} = {user}" : "");

    /// <summary>Whether a field type fits a property's CLR type (nullable or not).</summary>
    public static bool Fits(string? type, Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        return type switch
        {
            "number" or "lookup" => t == typeof(int) || t == typeof(long) || t == typeof(short),
            "decimal" => t == typeof(decimal) || t == typeof(double) || t == typeof(float),
            "date" or "datetime" => t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly),
            "bool" => t == typeof(bool),
            _ => t == typeof(string),
        };
    }

    /// <summary>
    /// The definition check of <c>adopt</c> (<paramref name="fieldTypes"/>: slug to type of the model's fields): an entity of <paramref name="catalog"/>, each field mapped to a scalar
    /// property whose CLR type fits, the system columns among <see cref="SystemSlugs"/> (is-active and created-at always; all of them when writable), no <c>legacy</c> and no
    /// <c>indexes</c> (the table is not the model's), and no write of an entity the catalog writes.
    /// </summary>
    public static void Validate(JsonObject root, IReadOnlyDictionary<string, string?> fieldTypes, EntityCatalog catalog, List<DefinitionFieldError> errors,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? referenceTargets = null)
    {
        if (root["adopt"] is not { } node) return;
        const string at = "/adopt";
        static string Both(string en, string fa) => en + " | " + fa;
        if (node is not JsonObject adopt) { errors.Add(new(at, "wrong-type", "Def_Err_Type", Both("adopt is { entity, columns, system, write }.", "adopt به شکل { entity, columns, system, write } است."))); return; }
        foreach (var p in adopt) if (!CatalogInputs.Of("model.adopt").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of adopt."));
        if (root["legacy"] is not null) errors.Add(new("/legacy", "not-applicable", "Def_Err_Type", Both("An adopted model takes no legacy record type: its table is the entity's.", "مدلِ پذیرفته‌شده legacy ندارد: جدول آن جدولِ موجودیت است.")));
        if (root["indexes"] is not null) errors.Add(new("/indexes", "not-applicable", "Def_Err_Type", Both("An adopted model declares no indexes: its table is the entity's.", "مدلِ پذیرفته‌شده ایندکس تعریف نمی‌کند: جدول آن جدولِ موجودیت است.")));
        // SCRUM-1250 (wave 2f): a table named by the definition has no CLR entity: names are checked as identifiers, the field types are the model's own
        var store = AdoptedStore.Parse(adopt["table"]);
        var tableOnly = adopt["table"] is not null;
        EntityRegistration? entity = null;
        if (tableOnly)
        {
            if (store is null || !AdoptedStore.IsIdentifier(store.Name) || !AdoptedStore.IsIdentifier(store.Key) || !AdoptedStore.IsIdentifier(store.Schema)
                || (store.Base is { } sb && (!AdoptedStore.IsIdentifier(sb.Name) || !AdoptedStore.IsIdentifier(sb.Key) || !AdoptedStore.IsIdentifier(sb.Schema) || sb.Columns.Any(c => !AdoptedStore.IsIdentifier(c)))))
            {
                errors.Add(new($"{at}/table", "wrong-type", "Def_Err_Type", Both("table is { name, key, schema (optional), base (optional: { name, key, schema, columns }) } with plain identifiers.", "table به شکل { name, key, schema, base } با شناسه‌های ساده است.")));
                return;
            }
            if (adopt["base"] is not null) errors.Add(new($"{at}/base", "not-allowed", "Def_Err_Type", Both("A table-only adoption names its base table inside table.base.", "پذیرشِ فقط‌جدول جدولِ پایه را در table.base می‌آورد.")));
        }
        else if (catalog.Get(EntityJson.Str(adopt["entity"])) is not { } found)
        {
            errors.Add(new($"{at}/entity", "unknown-entity", "Def_Err_UnknownEntity", Both($"entity is one of the catalog: {string.Join(", ", catalog.Names)}.", "entity یکی از موجودیت‌های کاتالوگ است.")));
            return;
        }
        else entity = found;
        var label = entity?.Name ?? EntityJson.Str(adopt["entity"]) ?? store!.Name;
        PropertyInfo? Property(string name) => entity?.ClrType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        // the column or property a map names: a CLR property of the right type for an entity, a plain identifier for a table (its type is the field's)
        bool Named(string? name, Func<Type, bool> fits) => tableOnly ? AdoptedStore.IsIdentifier(name) : name is not null && Property(name) is { } pr && IsScalar(pr.PropertyType) && fits(pr.PropertyType);
        var columns = adopt["columns"] as JsonObject ?? [];
        // SCRUM-1250 (P1): base names the catalog entity that is the mapped base type of the adopted one (its base table holds part of the columns)
        if (!tableOnly && adopt["base"] is { } baseNode && (catalog.Get(EntityJson.Str(baseNode)) is not { } baseEntity || baseEntity.ClrType == entity!.ClrType || !baseEntity.ClrType.IsAssignableFrom(entity.ClrType)))
            errors.Add(new($"{at}/base", "unknown-entity", "Def_Err_UnknownEntity", Both($"base is the catalog entity {entity.Name} inherits from (its base table).", $"base موجودیتِ کاتالوگ است که {entity!.Name} از آن ارث می‌برد (جدولِ پایه‌ی آن).")));
        static bool IsName(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);
        // SCRUM-1250 (P3): a field stored in a side row: { child, key, where, column }; the entity and its properties are resolved from the EF model at start (Register)
        void SideRow(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{at}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.sideRow").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a side-row column map (child, key, where, column, table, rowKey, new)."));
            if (!IsName(EntityJson.Str(map["child"])) || !IsName(EntityJson.Str(map["key"])) || !IsName(EntityJson.Str(map["column"])))
                errors.Add(new(mapAt, "wrong-type", "Def_Err_Type", Both("A side-row field is { child (a mapped entity), key (its property with the record's id), where (fixed values), column (the property read and written) }.", "فیلدِ ردیفِ جانبی به شکل { child, key, where, column } است.")));
            // SCRUM-1250 (wave 2): a side table that holds at most one row per record (a one-to-one extension) names no where; the key alone picks the row
            if (map["where"] is { } whereNode && (whereNode is not JsonObject { Count: >= 1 and <= 3 } fixedValues || fixedValues.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is not { Length: > 0 and <= 100 })))
                errors.Add(new(mapAt + "/where", "required", "Def_Err_Required", Both("where gives 1 to 3 fixed text values (property to value) that pick the one side row; leave it out when the side table holds one row per record.", "where یک تا سه مقدارِ ثابتِ متنی می‌دهد که همان یک ردیفِ جانبی را مشخص می‌کند؛ اگر جدولِ جانبی برای هر رکورد یک ردیف دارد، آن را ننویسید.")));
            // SCRUM-1250 (wave 2f): a plain table instead of a mapped entity: table, rowKey (its own key column) and new (fixed values of the other required columns of a new row, {now} = the time of the write)
            if (map["table"] is not null && !IsName(EntityJson.Str(map["table"]))) errors.Add(new(mapAt + "/table", "wrong-type", "Def_Err_Type", "table is the plain name of the side table."));
            if (map["rowKey"] is not null && (map["table"] is null || !IsName(EntityJson.Str(map["rowKey"])))) errors.Add(new(mapAt + "/rowKey", "wrong-type", "Def_Err_Type", "rowKey is the plain name of the side row's own key column (with table)."));
            if (map["new"] is { } newNode && (map["table"] is null || newNode is not JsonObject { Count: <= 10 } newValues || newValues.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))
                errors.Add(new(mapAt + "/new", "wrong-type", "Def_Err_Type", "new gives the fixed values (column to text, {now} for the time) of the other required columns of a new side row (with table)."));
            if (type is not ("text" or "number" or "decimal" or "date" or "datetime" or "bool" or "choice"))
                errors.Add(new(mapAt, "not-allowed", "Def_Err_Type", Both($"A {type} field cannot be stored in a side row.", $"فیلدِ {type} در ردیفِ جانبی ذخیره نمی‌شود.")));
            SideUse(slug, mapAt);
        }
        // SCRUM-1250 (P4): a text field that lists the ids a join table links the record to: { links, key, value, exceptSelf, set }
        void LinkList(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{at}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.linkList").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a link-list column map (links, key, value, exceptSelf, set, where, table, order, text, separator, always, target, targetLabel, max)."));
            // SCRUM-1069: lines "name = text" instead of ids
            if (map["text"] is { } textNode && (!IsName(EntityJson.Str(textNode)) || map["exceptSelf"] is not null)) errors.Add(new(mapAt + "/text", "wrong-type", "Def_Err_Type", "text is the property of the text beside the name in value; such a list takes no exceptSelf."));
            if (map["separator"] is { } separator && (map["text"] is null || EntityJson.Str(separator) is not { Length: <= 10 } sign || sign.Trim().Length == 0)) errors.Add(new(mapAt + "/separator", "wrong-type", "Def_Err_Type", "separator is the sign between the name and the text of a line (with text only)."));
            if (map["always"] is { } always && !(map["text"] is not null && always is JsonObject row && EntityJson.Str(row["name"]) is { Length: > 0 and <= 100 } && row.All(p => p.Key is "name" or "text" && EntityJson.Str(p.Value) is not null)))
                errors.Add(new(mapAt + "/always", "wrong-type", "Def_Err_Type", "always is { name, text }: the line a list always has and the text it takes when blank (with text only)."));
            if (map["order"] is { } orderNode && !IsName(EntityJson.Str(orderNode))) errors.Add(new(mapAt + "/order", "wrong-type", "Def_Err_Type", "order is the property that keeps the place of a linked id in the list (1 for the first)."));
            // SCRUM-1080: what the ids are and how one is named
            if ((map["target"] is not null || map["targetLabel"] is not null) && (!RecordEntityLookups.EntityTarget.IsMatch(EntityJson.Str(map["target"]) ?? "") || !RecordLookups.IsLabel(EntityJson.Str(map["targetLabel"]))))
                errors.Add(new(mapAt + "/target", "wrong-type", "Def_Err_Type", "target is a platform entity (entity:Name) and comes with its targetLabel, a readable property or a template of them."));
            if (map["max"] is { } most && (map["target"] is null || !(most is JsonValue mv && mv.TryGetValue<int>(out var limit) && limit > 0))) errors.Add(new(mapAt + "/max", "wrong-type", "Def_Err_Type", "max is a whole number above zero, on a link list with a target."));   // SCRUM-1080
            if (map["table"] is not null && !IsName(EntityJson.Str(map["table"]))) errors.Add(new(mapAt + "/table", "wrong-type", "Def_Err_Type", "table is the plain name of the join table (instead of a mapped entity)."));
            if (!IsName(EntityJson.Str(map["links"])) || !IsName(EntityJson.Str(map["key"])) || !IsName(EntityJson.Str(map["value"])) || EntityJson.Str(map["key"]) == EntityJson.Str(map["value"]))
                errors.Add(new(mapAt, "wrong-type", "Def_Err_Type", Both("A link-list field is { links (a mapped entity), key (its property with the record's id), value (its property with the linked id), exceptSelf, set }.", "فیلدِ فهرستِ پیوند به شکل { links, key, value, exceptSelf, set } است.")));
            if (map["exceptSelf"] is { } es && !(es is JsonValue ev && ev.TryGetValue<bool>(out _))) errors.Add(new(mapAt + "/exceptSelf", "wrong-type", "Def_Err_Type", "exceptSelf is true or false."));
            if (map["set"] is { } setNode && (setNode is not JsonObject { Count: <= 10 } fixedSet || fixedSet.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))
                errors.Add(new(mapAt + "/set", "wrong-type", "Def_Err_Type", Both("set gives the fixed values (property to value) of the other columns of a new link row.", "set مقدارهای ثابتِ ستون‌های دیگرِ ردیفِ پیوندِ تازه را می‌دهد.")));
            if (map["where"] is { } onlyNode && (onlyNode is not JsonObject { Count: > 0 and <= 5 } only || only.Any(w => !IsName(w.Key) || EntityJson.Str(w.Value) is null)))   // SCRUM-1080
                errors.Add(new(mapAt + "/where", "wrong-type", "Def_Err_Type", "where gives the fixed values (property to value) of the rows that belong to this list, when several lists share the join table."));
            if (type != "text") errors.Add(new(mapAt, "not-allowed", "Def_Err_Type", Both("A link list is a text field (the ids, separated by commas).", "فهرستِ پیوند یک فیلدِ متنی است (شناسه‌ها با ویرگول).")));
            SideUse(slug, mapAt);
        }
        // SCRUM-1250 (P3, P4): what a field stored outside the record's own row may not be: unique, numbered, computed, a rollup, a rank, the model's title of a tree, or a field with roles of its own
        void SideUse(string slug, string mapAt)
        {
            var field = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => EntityJson.Str(f["slug"]) == slug);
            foreach (var use in new[] { "unique", "numbering", "rollup", "rank", "compute", "filter", "tree" })
                if (field?[use] is { } used && !(used is JsonValue uv && uv.TryGetValue<bool>(out var on) && !on))
                    errors.Add(new($"{mapAt}", "not-allowed", "Def_Err_Type", Both($"The field '{slug}' is stored outside the record's own row, so it takes no {use}.", $"فیلد «{slug}» بیرون از ردیفِ خودِ رکورد ذخیره می‌شود و {use} نمی‌گیرد.")));
            foreach (var unique in (root["unique"] as JsonArray ?? []).OfType<JsonObject>())
                if (EntityJson.Names(unique["fields"]).Contains(slug))
                    errors.Add(new($"{mapAt}", "not-allowed", "Def_Err_Type", Both($"The field '{slug}' is stored outside the record's own row, so no unique rule names it.", $"فیلد «{slug}» بیرون از ردیفِ خودِ رکورد ذخیره می‌شود و در قاعده‌ی یکتایی نمی‌آید.")));
        }
        // SCRUM-1302 (A8): a reference field on the entity's two columns: { id, type, types }
        void Reference(string slug, JsonObject refMap, IReadOnlyList<string> targets)
        {
            var refAt = $"{at}/columns/{slug}";
            foreach (var refPart in refMap)
                if (!CatalogInputs.Of("model.adopt.reference").Contains(refPart.Key)) errors.Add(new($"{refAt}/{refPart.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{refPart.Key}' is not a property of a reference column map (id, type, types)."));
            if (!Named(EntityJson.Str(refMap["id"]), t => Fits("number", t)))
                errors.Add(new(refAt + "/id", "unknown-property", "Def_Err_UnknownProperty", Both($"id is a whole-number property of {entity.Name}, the key of the row the reference points to.", $"id ویژگیِ عددیِ {entity.Name} است، کلیدِ ردیفی که ارجاع به آن اشاره می‌کند.")));
            if (refMap["type"] is null)
            {
                if (targets.Count != 1) errors.Add(new(refAt + "/type", "required", "Def_Err_Required", Both("A reference with more than one target maps the type (or module) column too.", "ارجاعِ چندمقصدی ستونِ نوع (یا ماژول) را هم نگاشت می‌کند.")));
                return;
            }
            if (!Named(EntityJson.Str(refMap["type"]), t => Fits("text", t)))
                errors.Add(new(refAt + "/type", "unknown-property", "Def_Err_UnknownProperty", Both($"type is a text property of {entity.Name}, the type or module of the row.", $"type ویژگیِ متنیِ {entity.Name} است، نوع یا ماژولِ ردیف.")));
            var refTypes = refMap["types"] as JsonObject;
            var storedValues = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets)
                if (EntityJson.Str(refTypes?[target]) is not { Length: > 0 } stored || !storedValues.Add(stored))
                    errors.Add(new($"{refAt}/types/{target}", "required", "Def_Err_Required", Both($"The target '{target}' has its own value of the type column.", $"مقصدِ «{target}» مقدارِ خودش را در ستونِ نوع دارد.")));
            foreach (var (listed, _) in refTypes ?? [])
                if (!targets.Contains(listed, StringComparer.Ordinal)) errors.Add(new($"{refAt}/types/{listed}", "unknown-target", "Def_Err_Type", Both($"'{listed}' is not a target of the field.", $"«{listed}» مقصدِ این فیلد نیست.")));
        }
        // SCRUM-1323 (G-WA): a field that keeps the entity's stored values: { column, values }, a text property and a distinct stored value per slug
        void StoredValues(string slug, string? type, JsonObject map)
        {
            var mapAt = $"{at}/columns/{slug}";
            foreach (var part in map)
                if (!CatalogInputs.Of("model.adopt.storedValues").Contains(part.Key)) errors.Add(new($"{mapAt}/{part.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{part.Key}' is not a property of a stored-values column map (column, values, empty)."));
            if (!Named(EntityJson.Str(map["column"]), t => Fits("text", t) && Fits(type, t)))
                errors.Add(new(mapAt + "/column", "unknown-property", "Def_Err_UnknownProperty", Both($"column is a text property of {entity.Name} that holds the field '{slug}'.", $"column ویژگیِ متنیِ {entity.Name} است که فیلدِ «{slug}» را نگه می‌دارد.")));
            if (map["empty"] is { } none && (none is not JsonValue noneValue || !noneValue.TryGetValue<string>(out _))) errors.Add(new(mapAt + "/empty", "wrong-type", "Def_Err_Type", "empty is the text the column stores for no value."));
            if (map["values"] is null && map["empty"] is not null) return;   // SCRUM-1350: only what an empty value is stored as
            if (map["values"] is not JsonObject listed || listed.Count == 0) { errors.Add(new(mapAt + "/values", "required", "Def_Err_Required", Both("values maps each slug of the field to the value the column stores.", "values هر مقدارِ فیلد را به مقداری که ستون نگه می‌دارد نگاشت می‌کند."))); return; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (value, stored) in listed)
                if (!Slug.IsValid(value) || EntityJson.Str(stored) is not { Length: > 0 } text || !seen.Add(text) && type != "status")   // SCRUM-1350: statuses of a flow may share one
                    errors.Add(new($"{mapAt}/values/{value}", "wrong-type", "Def_Err_Type", Both("Each slug maps to its own non-empty stored value.", "هر مقدار به مقدارِ ذخیره‌شده‌ی ناتهیِ خودش نگاشت می‌شود.")));
        }
        foreach (var (slug, type) in fieldTypes.Where(f => columns.ContainsKey(f.Key)))   // SCRUM-1418: a field without an entry has a column of its own
        {
            if (type == ModelReferences.Type && columns[slug] is JsonObject twoColumns) { Reference(slug, twoColumns, referenceTargets?.GetValueOrDefault(slug) ?? []); continue; }
            if (columns[slug] is JsonObject sideMap && sideMap["child"] is not null) { SideRow(slug, type, sideMap); continue; }   // SCRUM-1250 (P3)
            if (columns[slug] is JsonObject linkMap && linkMap["links"] is not null) { LinkList(slug, type, linkMap); continue; }   // SCRUM-1250 (P4)
            if (columns[slug] is JsonObject storedMap) { StoredValues(slug, type, storedMap); continue; }
            if (EntityJson.Str(columns[slug]) is not { } propertyName) { errors.Add(new($"{at}/columns/{slug}", "required", "Def_Err_Required", Both($"The field '{slug}' is mapped to a property of {entity.Name}.", $"فیلد «{slug}» به ویژگی‌ای از {entity.Name} نگاشت می‌شود."))); continue; }
            if (!Named(propertyName, _ => true))
                errors.Add(new($"{at}/columns/{slug}", "unknown-property", "Def_Err_UnknownProperty", Both($"'{propertyName}' is not a mapped property of {label}.", $"«{propertyName}» ویژگیِ نگاشت‌شده‌ی {label} نیست.")));
            else if (!tableOnly && !Fits(type, Property(propertyName)!.PropertyType))
                errors.Add(new($"{at}/columns/{slug}", "wrong-type", "Def_Err_Type", Both($"The field '{slug}' ({type}) does not fit {propertyName} ({Property(propertyName)!.PropertyType.Name}).", $"فیلد «{slug}» با نوعِ {propertyName} جور نیست.")));
        }
        foreach (var (slug, _) in columns) if (!fieldTypes.ContainsKey(slug)) errors.Add(new($"{at}/columns/{slug}", "unknown-field", "Def_Err_UnknownField", Both($"'{slug}' is not a field of the model.", $"«{slug}» فیلدِ مدل نیست.")));
        var system = adopt["system"] as JsonObject ?? [];
        foreach (var (slug, value) in system)
            if (value is null && SystemSlugs.Contains(slug, StringComparer.Ordinal)) continue;   // SCRUM-1323 (G-WA): the table has no such column; SCRUM-1250 (P2): is-active and created-at too
            else if (!(SystemSlugs.Contains(slug, StringComparer.Ordinal) || slug == VersionSlug) || !Named(EntityJson.Str(value), t => slug == VersionSlug ? t == typeof(byte[]) : true) && !(slug == VersionSlug && !tableOnly && EntityJson.Str(value) is { } vn && Property(vn)?.PropertyType == typeof(byte[])))
                errors.Add(new($"{at}/system/{slug}", "unknown-property", "Def_Err_UnknownProperty", Both($"system maps {string.Join(", ", SystemSlugs)} (and {VersionSlug}, a byte[] row version) to properties of {label}.", "system ستون‌های سیستمی (و row-version، نسخه‌ی ردیف از نوع byte[]) را به ویژگی‌های موجودیت نگاشت می‌کند.")));
        var write = adopt["write"] is JsonValue wv && wv.TryGetValue<bool>(out var w) ? w : (bool?)null;
        if (adopt["write"] is not null && write is null) errors.Add(new($"{at}/write", "wrong-type", "Def_Err_Type", "write is true or false."));
        // SCRUM-1323 (G-WA): a writable one names every system column, null for one its table lacks (is-active and created-at are always properties)
        foreach (var slug in write == true ? SystemSlugs : Required)
            if (!system.ContainsKey(slug))   // SCRUM-1250 (P2): null says the table has no such column; a name left out is still refused
                errors.Add(new($"{at}/system/{slug}", "required", "Def_Err_Required", Both($"An adopted model maps '{slug}'{(write == true ? " when it is writable (null when its table has no such column)" : "")}.", $"مدلِ پذیرفته‌شده «{slug}» را نگاشت می‌کند.")));
        if (write == true && entity is not null && (entity.Writable.Count > 0 || entity.CreatePermission is not null || entity.EditPermission is not null || entity.DeletePermission is not null))
            errors.Add(new($"{at}/write", "not-allowed", "Def_Err_Type", Both($"The catalog writes {entity.Name}; an adoption of it is read only (one writer per table).", $"کاتالوگ {entity.Name} را می‌نویسد؛ پذیرش آن فقط‌خواندنی است.")));
    }

    private static bool IsScalar(Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly) || t == typeof(Guid);
    }

    private static string Bracket(string name) => "[" + name.Replace("]", "]]") + "]";

    private static string TableName(IEntityType t) => $"{Bracket(t.GetSchema() ?? "dbo")}.{Bracket(t.GetTableName()!)}";

    /// <summary>SCRUM-1250 (P3, P4): the side tables of the fields stored outside the row, by the name of their mapped entity (not required in the catalog: nothing of them is read but the named columns).</summary>
    private static void ResolveSides(ModelAdoption adopt, IModel model, string where, Dictionary<string, string> columns, List<string> problems,
        out Dictionary<string, AdoptedChild> children, out Dictionary<string, AdoptedLinks> linkLists)
    {
        (IEntityType Type, Func<string, string?> Column)? Side(string entityName, string slug)
        {
            var side = model.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == entityName && t.GetTableName() is not null);
            if (side is null) { problems.Add($"{where}: '{entityName}' (the field '{slug}') is not a mapped entity with a table."); return null; }
            var sideStore = StoreObjectIdentifier.Table(side.GetTableName()!, side.GetSchema());
            return (side, name =>
            {
                if (side.FindProperty(name)?.GetColumnName(sideStore) is { } found) return Bracket(found);
                problems.Add($"{where}: '{name}' is not a mapped column of {entityName} (the field '{slug}').");
                return null;
            });
        }
        children = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);
        linkLists = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);
        if (columns.TryGetValue("id", out var ownKey))
        {
            foreach (var (slug, map) in adopt.Children)
            {
                if (map.Table is { } plainTable)   // SCRUM-1250 (wave 2f): a plain table, no EF entity
                {
                    var names = map.Where.Keys.Append(map.Key).Append(map.Column).Concat(map.New.Keys).Append(map.RowKeyColumn ?? map.Key).Append(plainTable);
                    if (names.Any(n => !AdoptedStore.IsIdentifier(n))) { problems.Add($"{where}: the side table of '{slug}' names something that is not a plain identifier."); continue; }
                    var plain = new AdoptedChild($"[dbo].{Bracket(plainTable)}", Bracket(map.Key), map.Where.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal), Bracket(map.Column))
                    {
                        Entity = map.Child, RowKey = Bracket(map.RowKeyColumn ?? map.Key), Table = plainTable,
                        Defaults = () => map.New.Select(n => (Bracket(n.Key), n.Value == "{now}" ? (object?)DateTime.Now : n.Value)).ToList(),
                    };
                    children[slug] = plain;
                    columns[slug] = ChildReadSql(plain, ownKey);
                    continue;
                }
                if (Side(map.Child, slug) is not { } side) continue;
                var fixedValues = map.Where.Select(w => (Column: side.Column(w.Key), w.Value)).ToList();
                if (side.Column(map.Key) is not { } keyColumn || side.Column(map.Column) is not { } valueColumn || fixedValues.Any(w => w.Column is null)) continue;
                var resolved = new AdoptedChild(TableName(side.Type), keyColumn, fixedValues.ToDictionary(w => w.Column!, w => w.Value, StringComparer.Ordinal), valueColumn)
                {
                    Entity = side.Type.ClrType.Name,
                    RowKey = side.Type.FindPrimaryKey()?.Properties is [var rowKey] && rowKey.GetColumnName(StoreObjectIdentifier.Table(side.Type.GetTableName()!, side.Type.GetSchema())) is { } rk ? Bracket(rk) : null,
                    Defaults = NewRowDefaults(side.Type),
                };
                children[slug] = resolved;
                columns[slug] = ChildReadSql(resolved, ownKey);
            }
            foreach (var (slug, map) in adopt.Links)
            {
                if (map.Table is { } joinTable)   // SCRUM-1250 (wave 2f): a plain join table, no EF entity
                {
                    if (new[] { joinTable, map.Key, map.Value }.Concat(map.Set.Keys).Concat(map.Where.Keys).Append(map.Order ?? map.Key).Append(map.Text ?? map.Key).Any(n => !AdoptedStore.IsIdentifier(n))) { problems.Add($"{where}: the join table of '{slug}' names something that is not a plain identifier."); continue; }
                    var plain = new AdoptedLinks($"[dbo].{Bracket(joinTable)}", Bracket(map.Key), Bracket(map.Value), map.ExceptSelf, map.Set.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal)) { Table = joinTable, Where = map.Where.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal), Target = map.Target, TargetLabel = map.TargetLabel, Max = map.Max, Order = map.Order is null ? null : Bracket(map.Order), Text = map.Text is null ? null : Bracket(map.Text), Separator = map.Separator, Always = map.Always };
                    linkLists[slug] = plain;
                    columns[slug] = LinksReadSql(plain, ownKey);
                    continue;
                }
                if (Side(map.Links, slug) is not { } side) continue;
                var fixedValues = map.Set.Select(w => (Column: side.Column(w.Key), w.Value)).ToList();
                if (side.Column(map.Key) is not { } keyColumn || side.Column(map.Value) is not { } valueColumn || fixedValues.Any(w => w.Column is null)) continue;
                var onlyValues = map.Where.Select(w => (Column: side.Column(w.Key), w.Value)).ToList();   // SCRUM-1080
                if (onlyValues.Any(w => w.Column is null)) continue;
                var orderColumn = map.Order is null ? null : side.Column(map.Order);
                if (map.Order is not null && orderColumn is null) continue;
                var textColumn = map.Text is null ? null : side.Column(map.Text);
                if (map.Text is not null && textColumn is null) continue;
                var resolved = new AdoptedLinks(TableName(side.Type), keyColumn, valueColumn, map.ExceptSelf, fixedValues.ToDictionary(w => w.Column!, w => w.Value, StringComparer.Ordinal)) { Where = onlyValues.ToDictionary(w => w.Column!, w => w.Value, StringComparer.Ordinal), Target = map.Target, TargetLabel = map.TargetLabel, Max = map.Max, Order = orderColumn, Text = textColumn, Separator = map.Separator, Always = map.Always };
                linkLists[slug] = resolved;
                columns[slug] = LinksReadSql(resolved, ownKey);
            }
        }
    }

    /// <summary>
    /// SCRUM-1250 (wave 2f): the table of a table-only adoption, read from the definition (no EF entity, no catalog row): the bracketed names of the table, the key and every mapped column; a
    /// table-per-type store reads the view over the child and the base table like an entity with a <c>base</c>. A name is a plain identifier (checked by <see cref="Validate"/>; here again
    /// before it is bracketed). The side tables of a child or link field still resolve from the EF model by their entity name.
    /// </summary>
    private static (AdoptedTable? Table, IReadOnlyList<string> Problems) ResolveTable(RecordType type, ModelAdoption adopt, AdoptedStore store, IModel model, string where, IReadOnlySet<string>? present)
    {
        if (!AdoptedStore.IsIdentifier(store.Name) || !AdoptedStore.IsIdentifier(store.Schema) || !AdoptedStore.IsIdentifier(store.Key)) return (null, [$"{where}: the table name is not a plain identifier."]);
        var baseColumns = new HashSet<string>(StringComparer.Ordinal);
        var childColumns = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<string>();
        string? ColumnOf(string name)
        {
            if (!AdoptedStore.IsIdentifier(name)) { problems.Add($"{where}: '{name}' is not a plain column name."); return null; }
            if (store.Base is { } b && b.Columns.Contains(name)) { baseColumns.Add(Bracket(name)); return Bracket(name); }
            childColumns.Add(Bracket(name));
            return Bracket(name);
        }
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slug, name) in adopt.Columns.Concat(adopt.System).Append(new KeyValuePair<string, string>("id", store.Key)))
            if (ColumnOf(name) is { } column) columns[slug] = column;
        var constants = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slug in Required.Where(adopt.Absent.Contains))
        {
            columns[slug] = ConstantSql(slug);
            constants.Add(slug);
        }
        var values = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.Values)
        {
            if (ColumnOf(map.Column) is not { } valueColumn) continue;
            values[slug] = map with { Column = valueColumn };
            columns[slug] = ValuesReadSql(valueColumn, map.Values, FlowOf(type, slug, columns));
        }
        var references = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.References)
        {
            var idColumn = ColumnOf(map.Id);
            var typeColumn = map.Type is null ? null : ColumnOf(map.Type);
            if (idColumn is null || (map.Type is not null && typeColumn is null)) continue;
            var resolved = new AdoptedReference(idColumn, typeColumn, map.Types);
            references[slug] = resolved;
            columns[slug] = ReadSql(resolved, type.Field(slug)?.Targets ?? map.Types.Keys.ToList());
        }
        ResolveSides(adopt, model, where, columns, problems, out var children, out var linkLists);
        if (problems.Count > 0) return (null, problems);
        var tableName = $"{Bracket(store.Schema)}.{Bracket(store.Name)}";
        OwnColumns(type, adopt, tableName, present, columns, constants);
        if (store.Base is not { } baseStore)
            return (new AdoptedTable(tableName, columns) { References = references, Values = values, Constants = constants, Children = children, Links = linkLists }, []);
        if (!RecordSql.IsModelKey(type.Key, out var moduleSlug, out var modelSlug)) return (null, [$"{where}: only a model adopts a table over two tables."]);
        var key = columns["id"];
        if (!AdoptedStore.IsIdentifier(baseStore.Name) || !AdoptedStore.IsIdentifier(baseStore.Schema) || !AdoptedStore.IsIdentifier(baseStore.Key)) return (null, [$"{where}: the base table name is not a plain identifier."]);
        baseColumns.Remove(key);
        if (childColumns.FirstOrDefault(c => c != key && baseColumns.Contains(c)) is { } twice)
            return (null, [$"{where}: the column {twice} is mapped in both tables; the view cannot carry both under one name."]);
        return (new AdoptedTable(ModelSql.Table(moduleSlug, modelSlug), columns)
        {
            References = references, Values = values, Constants = constants, Children = children, Links = linkLists, BaseColumns = baseColumns,
            Parts = new AdoptedParts(tableName, $"{Bracket(baseStore.Schema)}.{Bracket(baseStore.Name)}", key, Bracket(baseStore.Key)),
        }, []);
    }

    /// <summary>
    /// Resolves the table of the adopted model <paramref name="type"/> from the EF metadata (<paramref name="model"/>) of its catalog entity and records it (<see cref="TableOf"/>); the
    /// problems (an entity that is not in the catalog or not mapped, a property that is not a mapped column) are reported and the model is left unresolved (its reads fail closed).
    /// </summary>
    /// <remarks>SCRUM-1418: <paramref name="present"/>: the own columns the database has, as <c>[schema].[table].[x-slug]</c>; null when it was not asked (every one counts as there).</remarks>
    public static IReadOnlyList<string> Register(RecordType type, EntityCatalog catalog, IModel model, IReadOnlySet<string>? present = null)
    {
        var (table, problems) = Resolve(type, catalog, model, present);
        if (table is not null) Set(type.Key, table);
        return problems;
    }

    /// <summary>What <see cref="Register"/> records, without recording it (SCRUM-1418: the schema plans a draft by it); no table when the adoption is refused.</summary>
    public static (AdoptedTable? Table, IReadOnlyList<string> Problems) Resolve(RecordType type, EntityCatalog catalog, IModel model, IReadOnlySet<string>? present = null)
    {
        if (type.Adopt is not { } adopt) return (null, []);
        var where = $"model {type.Key}: adopt";
        if (AdoptedTables.Refused(type.Key, adopt, catalog, model) is { } refused) return (null, [$"{where}: {refused}"]);   // SCRUM-1398
        if (adopt.Store is { } named) return ResolveTable(type, adopt, named, model, where, present);   // SCRUM-1250 (wave 2f): no entity, the definition names the table
        if (catalog.Get(adopt.Entity) is not { } entity || model.FindEntityType(entity.ClrType) is not { } efType || efType.GetTableName() is not { } tableName)
            return (null, [$"{where}: '{adopt.Entity}' is not a mapped entity of the catalog."]);
        var store = StoreObjectIdentifier.Table(tableName, efType.GetSchema());
        var problems = new List<string>();
        // SCRUM-1250 (P1): a table-per-type entity: each property is a column of the child table or of the base table
        StoreObjectIdentifier? baseStore = null;
        IEntityType? baseType = null;
        if (adopt.Base is { } baseName)
        {
            baseType = catalog.Get(baseName) is { } baseEntity ? model.FindEntityType(baseEntity.ClrType) : null;
            if (baseType?.GetTableName() is not { } baseTable || efType.BaseType != baseType || TableName(baseType) == TableName(efType))
                return (null, [$"{where}: '{baseName}' is not the mapped base entity of {entity.Name} with a table of its own."]);
            baseStore = StoreObjectIdentifier.Table(baseTable, baseType.GetSchema());
        }
        var childColumns = new HashSet<string>(StringComparer.Ordinal);
        var baseColumns = new HashSet<string>(StringComparer.Ordinal);
        string? ColumnOf(string propertyName)
        {
            var property = efType.FindProperty(propertyName);
            if (property?.GetColumnName(store) is { } own) { childColumns.Add(Bracket(own)); return Bracket(own); }
            if (baseStore is { } inBase && property?.GetColumnName(inBase) is { } inherited) { baseColumns.Add(Bracket(inherited)); return Bracket(inherited); }
            problems.Add($"{where}: '{propertyName}' is not a mapped column of {entity.Name}.");
            return null;
        }
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slug, propertyName) in adopt.Columns.Concat(adopt.System).Append(new KeyValuePair<string, string>("id", entity.KeyProperty)))
            if (ColumnOf(propertyName) is { } column) columns[slug] = column;
        // SCRUM-1250 (P2): a required system column the table lacks reads a constant
        var constants = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slug in Required.Where(adopt.Absent.Contains))
        {
            columns[slug] = ConstantSql(slug);
            constants.Add(slug);
        }
        // SCRUM-1323 (G-WA): a field that keeps the entity's stored values reads as the model's slugs and is written as stored
        var values = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.Values)
        {
            if (ColumnOf(map.Column) is not { } valueColumn) continue;
            values[slug] = map with { Column = valueColumn };
            columns[slug] = ValuesReadSql(valueColumn, map.Values, FlowOf(type, slug, columns));
        }
        // SCRUM-1302 (A8): a reference on two columns reads as target/id and is written to both
        var references = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.References)
        {
            var idColumn = ColumnOf(map.Id);
            var typeColumn = map.Type is null ? null : ColumnOf(map.Type);
            if (idColumn is null || (map.Type is not null && typeColumn is null)) continue;
            var resolved = new AdoptedReference(idColumn, typeColumn, map.Types);
            references[slug] = resolved;
            columns[slug] = ReadSql(resolved, type.Field(slug)?.Targets ?? map.Types.Keys.ToList());
        }
        ResolveSides(adopt, model, where, columns, problems, out var children, out var linkLists);
        if (problems.Count > 0) return (null, problems);
        OwnColumns(type, adopt, TableName(efType), present, columns, constants);
        if (baseType is null) return (new AdoptedTable(TableName(efType), columns) { References = references, Values = values, Constants = constants, Children = children, Links = linkLists }, []);
        // SCRUM-1250 (P1): the model reads the view [module].[model]; the writes go to the two real tables
        if (!RecordSql.IsModelKey(type.Key, out var moduleSlug, out var modelSlug)) return (null, [$"{where}: only a model adopts an entity over two tables."]);
        var key = columns["id"];
        if (baseType.FindProperty(entity.KeyProperty)?.GetColumnName(baseStore!.Value) is not { } baseKeyName) return (null, [$"{where}: the key of {entity.Name} is not a column of its base table."]);
        baseColumns.Remove(key);
        if (childColumns.FirstOrDefault(c => c != key && baseColumns.Contains(c)) is { } twice)
            return (null, [$"{where}: the column {twice} is mapped in both tables of {entity.Name}; the view cannot carry both under one name."]);
        var table = new AdoptedTable(ModelSql.Table(moduleSlug, modelSlug), columns)
        {
            References = references, Values = values, Constants = constants, Children = children, Links = linkLists, BaseColumns = baseColumns,
            Parts = new AdoptedParts(TableName(efType), TableName(baseType), key, Bracket(baseKeyName)),
        };
        // a base column that takes no null, has no default and is not mapped makes every insert fail: said at start (the model still reads); SCRUM-1418: one a field left got a default
        if (!adopt.Write) return (table, []);
        var left = adopt.Earlier is not { } earlier ? [] : earlier.Columns.Values.Concat(earlier.Values.Values.Select(v => v.Column)).Concat(earlier.References.Values.SelectMany(r => new[] { r.Id, r.Type ?? r.Id })).ToHashSet(StringComparer.Ordinal);
        return (table, baseType.GetProperties().Where(p => !p.IsNullable && !left.Contains(p.Name) && p.ValueGenerated == ValueGenerated.Never && p.GetDefaultValueSql(baseStore.Value) is null && !p.TryGetDefaultValue(baseStore.Value, out _)
                && p.GetColumnName(baseStore.Value) is { } name && !baseColumns.Contains(Bracket(name)) && Bracket(name) != Bracket(baseKeyName))
            .Select(p => $"{where}: base column '{p.GetColumnName(baseStore.Value)}' is required and not mapped.").ToList());
    }
}
