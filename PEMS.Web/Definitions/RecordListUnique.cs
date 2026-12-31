using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>A unique rule in which a field holds a list in one text (its <c>normalize</c> says so: <c>{ "list": "," }</c>), either way round:
/// <c>{ "fields": ["aliases"], "separator": ",", "against": ["code", "name", "aliases"], "message":... }</c> or <c>{ "fields": ["code"], "separator": ",",
/// "against": ["code", "aliases"] }</c>. A field that holds no list is compared as a whole.</summary>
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

    /// <summary>The fields of a rule that hold a list; when none says so, the field the rule is on.</summary>
    private static HashSet<string> Lists(RecordModel type, string field, IReadOnlyList<string> against, string separator)
    {
        var lists = against.Append(field).Where(n => RecordFields.Of(type, n)?.Normalize?.Any(s => s.Kind == "list" && s.From == separator) == true)
            .ToHashSet(StringComparer.Ordinal);
        return lists.Count > 0 ? lists : [field];
    }

    /// <summary>Whether another row (of those the rule's <c>where</c> names) holds <paramref name="value"/>, or an entry of it when it is a list.</summary>
    public static async Task<bool> TakenAsync(PEMSDbContext db, RecordModel type, JsonObject rule, object? value, int? self, string? userName,
        CancellationToken ct)
    {
        var separator = Str(rule[Separator])!;
        var field = EntityJson.Names(rule["fields"])[0];
        var against = EntityJson.Names(rule[Against]);
        var lists = Lists(type, field, against, separator);
        var text = (value as string)?.Trim() ?? "";
        IReadOnlyList<string> entries = lists.Contains(field) ? Entries(text, separator) : text.Length > 0 ? [text] : [];
        if (entries.Count == 0) return false;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add("(" + string.Join(" OR ",
            against.SelectMany(name => entries
                .Select(entry => $"CHARINDEX({filter.Param(entry.ToLowerInvariant())}, LOWER({RecordSql.Column(type, name)})) > 0"))) + ")");
        filter.Fixed(rule["where"] as JsonObject, userName);
        if (self is { } id) filter.Add($"{RecordSql.Column(type, "id")} <> {filter.Param(id)}");
        var sql = $"SELECT {string.Join(", ", against.Select(name => RecordSql.Column(type, name)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};";
        return (await RecordDb.RowsAsync(db, sql, parameters, against, ct)).Any(row => against.Any(name => Holds(row, name, lists, entries, separator)));
    }

    /// <summary>Whether a row holds one of the entries in the field <paramref name="name"/>: as an entry of the list it holds, else as the whole value.
    /// Pure.</summary>
    public static bool Holds(IReadOnlyDictionary<string, object?> row, string name, IReadOnlySet<string> lists, IReadOnlyList<string> entries,
        string separator)
    {
        var text = row.GetValueOrDefault(name) as string;
        return lists.Contains(name) ? Entries(text, separator).Intersect(entries, StringComparer.OrdinalIgnoreCase).Any()
            : entries.Contains(text?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
    }
}
