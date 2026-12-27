using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// record-similar, the rows of a model whose name is the typed name or resembles it, so a form can warn before a second row of the same thing is made
// (a new maker, a new supplier, a new customer typed by hand).
//   { "kind": "grid", "provider": "record-similar", "parameters": {
//       "recordType": "example.maker", "where": { "is-active": true }, "field": "name", "normalized": "normalized-name", "text": "name", "min": 2, "max": 10 }
//       }
//   "text" names the request parameter that carries the typed name (default "text"). A typed name shorter than "min" characters (default 2) reads no row.
//   Names are compared by their letters and digits only, in upper case (SimilarNames.Key): "S+C Ltd." is "SCLTD".
//   "normalized" names a field that stores that form of "field"; the rows are then narrowed in the database (the same first three characters, or one form
//   inside the other) to at most MaxCompared rows before they are compared. Without it the form is computed from "field" for at most MaxCompared rows of the
//   where.
//   Rows: id, name and match: "Exact" (the same form) or "Similar" (both forms of 4 characters or more and one inside the other, or an edit distance of at most
//   15 percent of the longer form, at least 1). Every exact row, then at most "max" similar ones (1 to 50, default 10). Read under the model's read right and
//   row access.

/// <summary>The comparison of <c>record-similar</c>. Pure.</summary>
public static class SimilarNames
{
    /// <summary>The form of a name that is compared: its letters and digits, in upper case.</summary>
    public static string Key(string? s) => new string((s ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>The names of <paramref name="existing"/> (name, compared form) that are the typed name (Exact) or resemble it (Similar, at most
    /// <paramref name="max"/>), in the order given.</summary>
    public static (List<T> Exact, List<T> Similar) Find<T>(string typed, IEnumerable<(T Row, string Normalized)> existing, int max = 10)
    {
        var key = Key(typed);
        var exact = new List<T>();
        var similar = new List<T>();
        if (key.Length == 0) return (exact, similar);
        foreach (var (row, normalized) in existing)
        {
            if (normalized.Length == 0) continue;
            if (normalized == key) { exact.Add(row); continue; }
            var shorter = Math.Min(normalized.Length, key.Length);
            var contains = shorter >= 4 && (normalized.Contains(key, StringComparison.Ordinal) || key.Contains(normalized, StringComparison.Ordinal));
            var threshold = Math.Max(1, (int)Math.Floor(Math.Max(normalized.Length, key.Length) * 0.15));
            if (contains || (shorter >= 4 && Distance(normalized, key) <= threshold)) similar.Add(row);
        }
        return (exact, similar.Take(max).ToList());
    }

    /// <summary>The edit distance of two texts (insert, delete, replace).</summary>
    public static int Distance(string a, string b)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}

/// <summary>The rows of a model whose name is the typed name or resembles it (see the head of the file).</summary>
public sealed class RecordSimilarProvider(IServiceScopeFactory scopes) : TypedTextSource(scopes, "record-similar")
{
    public const int MaxCompared = 500;

    protected override IReadOnlyDictionary<string, bool> Fields { get;
        } = new Dictionary<string, bool>(StringComparer.Ordinal) { ["field"] = true, ["normalized"] = false };
    protected override int MaxRows => MaxCompared;

    protected override void CheckMore(JsonObject parameters, List<DefinitionFieldError> errors)
        => errors.ExpectRange(parameters["min"], 1, 20, "/min", "min is a whole number from 1 to 20.");

    /// <summary>The typed name as it is read: trimmed, runs of white space as one space.</summary>
    public static string Typed(string? text) => System.Text.RegularExpressions.Regex.Replace((text ?? string.Empty).Trim(), @"\s{2,}", " ");

    protected override string? Typed(GridDataRequest request, string? text)
        => Typed(text) is var typed && typed.Length >= Number(request, "min", 2) && SimilarNames.Key(typed).Length > 0 ? typed : null;

    /// <summary>The condition that narrows the rows in the database by the stored form: the same first three characters, or one form inside the other. The key
    /// holds letters and digits only.</summary>
    public static string NarrowSql(string column, string key, Func<object?, string> param)
    {
        var first = key.Length >= 3 ? key[..3] : key;
        var whole = param(key);
        return $"({column} LIKE {param(first + "%")} OR {column} LIKE {param("%" + key + "%")} OR {whole} LIKE N'%' + {column} + N'%')";
    }

    protected override void Narrow(RecordFilter filter, RecordType type, GridDataRequest request, string typed)
    {
        if (request.Parameters.GetValueOrDefault("normalized") is { } stored)
            filter.Add(NarrowSql(RecordSql.Column(type, stored), SimilarNames.Key(typed), filter.Param));
    }

    protected override List<Dictionary<string, object?>> Matches(GridDataRequest request, string typed, List<Dictionary<string, object?>> rows)
    {
        var (name, stored) = (request.Parameters["field"]!, request.Parameters.GetValueOrDefault("normalized"));
        var (exact, similar) = SimilarNames.Find(typed,
            rows.Select(r => (r, stored is null ? SimilarNames.Key(MatchedRows.Text(r, name)) : MatchedRows.Text(r, stored))), Number(request, "max", 10));
        Dictionary<string, object?> Row(Dictionary<string, object?> r, string match)
            => new(StringComparer.Ordinal) { ["id"] = RecordLookups.Id(r["id"]), ["name"] = MatchedRows.Text(r, name), ["match"] = match };
        return exact.Select(r => Row(r, "Exact")).Concat(similar.Select(r => Row(r, "Similar"))).ToList();
    }
}
