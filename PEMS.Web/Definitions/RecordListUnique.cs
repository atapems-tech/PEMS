using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// a unique rule over a field that holds a list in one text: <c>{ "fields": ["aliases"], "separator": ",", "against": ["code", "name", "aliases"], "message":
/// ... }</c>. The rule is broken when an entry of the list is, whatever the case, the value of one of the <c>against</c> fields of another row, or an entry of
/// that row's list when it is the same field.
/// </summary>
public static class RecordListUnique
{
    public const string Separator = "separator", Against = "against";

    public static bool Is(JsonObject? rule) => Str(rule?[Separator]) is { Length: > 0 };

    public static void Check(JsonObject rule, string at, List<DefinitionFieldError> errors)
    {
        if (rule[Separator] is null && rule[Against] is null) return;
        if (Str(rule[Separator]) is not { Length: 1 } || EntityJson.Names(rule[Against]).Count == 0 || EntityJson.Names(rule["fields"]).Count != 1)
            errors.Add(new($"{at}/{Separator}", "wrong-fields", "Def_Err_Type",
                "separator is one character, with against (the fields the entries are compared with), on a rule of exactly one field."));
        RecordFields.CheckNames(EntityJson.Names(rule[Against]), $"{at}/{Against}", errors);
    }

    /// <summary>The entries of a list text: trimmed, without empty ones, each once whatever its case.</summary>
    public static IReadOnlyList<string> Entries(string? text, string separator)
        => (text ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Whether another row (of those the rule's <c>where</c> names) holds an entry of <paramref name="value"/>.</summary>
    public static async Task<bool> TakenAsync(PEMSDbContext db, RecordType type, JsonObject rule, object? value, int? self, string? userName,
        CancellationToken ct)
    {
        var separator = Str(rule[Separator])!;
        var entries = Entries(value as string, separator);
        if (entries.Count == 0) return false;
        var against = EntityJson.Names(rule[Against]);
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add("(" + string.Join(" OR ",
            against.SelectMany(name => entries
                .Select(entry => $"CHARINDEX({filter.Param(entry.ToLowerInvariant())}, LOWER({RecordSql.Column(type, name)})) > 0"))) + ")");
        filter.Fixed(rule["where"] as JsonObject, userName);
        if (self is { } id) filter.Add($"{RecordSql.Column(type, "id")} <> {filter.Param(id)}");
        var sql = $"SELECT {string.Join(", ", against.Select(name => RecordSql.Column(type, name)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};";
        var list = EntityJson.Names(rule["fields"])[0];
        return (await RecordDb.RowsAsync(db, sql, parameters, against, ct)).Any(row => against.Any(name => Holds(row, name, list, entries, separator)));
    }

    /// <summary>Whether a row holds one of the entries in the field <paramref name="name"/>: as an entry of its own list, else as the whole value.
    /// Pure.</summary>
    public static bool Holds(IReadOnlyDictionary<string, object?> row, string name, string list, IReadOnlyList<string> entries, string separator)
    {
        var text = row.GetValueOrDefault(name) as string;
        return name == list ? Entries(text, separator).Intersect(entries, StringComparer.OrdinalIgnoreCase).Any()
            : entries.Contains(text?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
    }
}
