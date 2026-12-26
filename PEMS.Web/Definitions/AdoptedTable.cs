using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Metadata;

namespace PEMS.Web.Definitions;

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
