using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1348: the platform table a reference list writes to (<c>table</c> of the list), so a new list needs no code: <c>entity</c> (the table's entity), <c>key</c> (the property that holds the row key) or
/// <c>matchBy</c> (the values that find a row where the table has no key), <c>addOnly</c> (a missing row is added; a stored one is never changed, retired or remembered), <c>whenNone</c> (with addOnly: a
/// row is added only while the table has no row with its value of this property), <c>onlyEmpty</c>, <c>fillEmpty</c>, <c>name</c> and <c>aliases</c> (with addOnly as well: the catalogue says what each does), <c>defaults</c> (values of a new row only), <c>lookups</c> (the values that name a row of another table by its code) and
/// <c>links</c> (the collections a row's <c>links</c> fill, by the codes of their targets).
/// </summary>
public sealed record ReferenceTable(string Entity, string? Key, IReadOnlyList<string>? MatchBy, bool AddOnly, string? WhenNone,
    IReadOnlyDictionary<string, string> Defaults, IReadOnlyDictionary<string, ReferenceTarget> Lookups, IReadOnlyDictionary<string, ReferenceTarget> Links)
{
    /// <summary>With addOnly: rows are added only while the table has no row at all.</summary>
    public bool OnlyEmpty { get; init; }

    /// <summary>With addOnly: the properties a stored row gets from the list while they are empty.</summary>
    public IReadOnlyList<string> FillEmpty { get; init; } = [];

    /// <summary>With addOnly: the property with the name of a row; a new row whose key or name a stored row already goes by (key, name or alias) is left out.</summary>
    public string? Name { get; init; }

    /// <summary>With addOnly: the property with more codes of a stored row, separated by commas.</summary>
    public string? Aliases { get; init; }

    /// <summary>The tables whose rows the list names: they are filled first.</summary>
    public IEnumerable<string> Needs => Lookups.Values.Concat(Links.Values).Select(t => t.Entity).Where(e => e != Entity);

    /// <summary>The table of a valid single-list payload; null when it names none.</summary>
    public static ReferenceTable? Of(string payloadJson)
        => JsonNode.Parse(payloadJson) is not JsonObject root || root["table"] is not JsonObject table ? null : new ReferenceTable(
            Text(table["entity"]) ?? "", Text(table["key"]), (table["matchBy"] as JsonArray)?.Select(Text).OfType<string>().ToList(), Flag(table["addOnly"]), Text(table["whenNone"]),
            (table["defaults"] as JsonObject ?? []).ToDictionary(d => d.Key, d => Text(d.Value) ?? d.Value!.ToJsonString()), Targets(table["lookups"]), Targets(table["links"]))
        {
            OnlyEmpty = Flag(table["onlyEmpty"]), FillEmpty = (table["fillEmpty"] as JsonArray)?.Select(Text).OfType<string>().ToList() ?? [], Name = Text(table["name"]), Aliases = Text(table["aliases"]),
        };

    /// <summary>What is wrong with the <c>table</c> of a list, as pointer (below the list) and message.</summary>
    public static IEnumerable<(string Pointer, string Message)> Problems(JsonObject list)
    {
        if (list["table"] is not { } node) yield break;
        if (node is not JsonObject table || Text(table["entity"]) is null) { yield return ("/table", "table is an object that names its entity."); yield break; }
        if (list["recordType"] is not null) yield return ("/table", "A list writes to a table or to a recordType, not both.");
        foreach (var p in table) if (!Inputs.Contains(p.Key)) yield return ("/table/" + p.Key, $"'{p.Key}' is not an input of table.");
        if ((table["key"] is null) == (table["matchBy"] is null)) yield return ("/table", "table names its key property or the values it is matched by (matchBy), not both or neither.");
        foreach (var input in new[] { "whenNone", "onlyEmpty", "fillEmpty", "name", "aliases" })
            if (table[input] is not null && !Flag(table["addOnly"])) yield return ("/table/" + input, input + " is for a list with addOnly.");
        foreach (var part in new[] { "lookups", "links" })
            foreach (var (name, target) in table[part] as JsonObject ?? [])
                if (target is not JsonObject t || Text(t["entity"]) is null || t.Any(p => !TargetInputs.Contains(p.Key))) yield return ($"/table/{part}/{name}", "A target is { entity, code, aliases, active, optional }.");
        var links = table["links"] as JsonObject ?? [];
        foreach (var row in (list["rows"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var (name, codes) in row["links"] as JsonObject ?? [])
                if (!links.ContainsKey(name) || codes is not JsonArray all || all.Any(c => Text(c) is null)) yield return ("/rows/links", $"Row '{Text(row["key"])}': links maps a link of the table to a list of codes ('{name}').");
    }

    private static CatalogInputs Inputs => CatalogInputs.Of("reference-data.table");
    private static CatalogInputs TargetInputs => CatalogInputs.Of("reference-data.table.target");

    private static Dictionary<string, ReferenceTarget> Targets(JsonNode? node)
        => (node as JsonObject ?? []).ToDictionary(t => t.Key, t => new ReferenceTarget(Text(t.Value!["entity"])!, Text(t.Value["code"]) ?? "Code", Text(t.Value["aliases"]), Flag(t.Value["active"]), Flag(t.Value["optional"])));

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}

/// <summary>The row of another table a code names: <paramref name="Code"/> its property (Code), <paramref name="Aliases"/> a property with more codes (comma separated), <paramref name="Active"/> active rows
/// only, <paramref name="Optional"/> an unknown code is written as nothing (without it the row is left out and reported).</summary>
public sealed record ReferenceTarget(string Entity, string Code, string? Aliases, bool Active, bool Optional);
