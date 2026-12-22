using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): record-similar, the rows of a model whose name is the typed name or resembles it, so a form can warn before a second row of the same thing is made
// (a new maker, a new supplier, a new customer typed by hand).
//   { "kind": "grid", "provider": "record-similar", "parameters": {
//       "recordType": "example.maker", "where": { "is-active": true }, "field": "name", "normalized": "normalized-name", "text": "name", "min": 2, "max": 10 } }
//   "text" names the request parameter that carries the typed name (default "text"). A typed name shorter than "min" characters (default 2) reads no row.
//   Names are compared by their letters and digits only, in upper case (SimilarNames.Key): "S+C Ltd." is "SCLTD".
//   "normalized" names a field that stores that form of "field"; the rows are then narrowed in the database (the same first three characters, or one form inside the other) to at most
//   MaxCompared rows before they are compared. Without it the form is computed from "field" for at most MaxCompared rows of the where.
//   Rows: id, name and match: "Exact" (the same form) or "Similar" (both forms of 4 characters or more and one inside the other, or an edit distance of at most 15 percent of the longer
//   form, at least 1). Every exact row, then at most "max" similar ones (1 to 50, default 10). Read under the model's read right and row access.

/// <summary>The comparison of <c>record-similar</c>. Pure.</summary>
public static class SimilarNames
{
    /// <summary>The form of a name that is compared: its letters and digits, in upper case.</summary>
    public static string Key(string? s) => new string((s ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>The names of <paramref name="existing"/> (name, compared form) that are the typed name (Exact) or resemble it (Similar, at most <paramref name="max"/>), in the order given.</summary>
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
public sealed class RecordSimilarProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxCompared = 500;
    public string Key => "record-similar";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "recordType", "where", "field", "normalized", "text", "min", "max" };

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record-similar."));
        if (parameters["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (!RecordSql.IsName(EntityJson.Str(parameters["field"]))) errors.Add(new("/field", "required", "Def_Err_Required", "field names the field that holds the name of a row."));
        if (parameters["normalized"] is { } normalized && !RecordSql.IsName(EntityJson.Str(normalized))) errors.Add(new("/normalized", "wrong-type", "Def_Err_Type", "normalized names the field that stores the letters and digits of the name in upper case."));
        if (parameters["text"] is { } text && !(EntityJson.Str(text) is { } textName && RecordLookups.ColumnName.IsMatch(textName)))
            errors.Add(new("/text", "wrong-type", "Def_Err_Type", "text names the request parameter that carries the typed name (letters and digits)."));
        if (parameters["min"] is { } min && !(min is JsonValue nv && nv.TryGetValue<int>(out var least) && least is >= 1 and <= 20)) errors.Add(new("/min", "range", "Def_Err_Range", "min is a whole number from 1 to 20."));
        if (parameters["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var most) && most is >= 1 and <= 50)) errors.Add(new("/max", "range", "Def_Err_Range", "max is a whole number from 1 to 50."));
        return errors;
    }

    /// <summary>The typed name as it is read: trimmed, runs of white space as one space.</summary>
    public static string Typed(string? text) => System.Text.RegularExpressions.Regex.Replace((text ?? string.Empty).Trim(), @"\s{2,}", " ");

    /// <summary>The condition that narrows the rows in the database by the stored form: the same first three characters, or one form inside the other. The key holds letters and digits only.</summary>
    public static string NarrowSql(string column, string key, Func<object?, string> param)
    {
        var first = key.Length >= 3 ? key[..3] : key;
        var whole = param(key);
        return $"({column} LIKE {param(first + "%")} OR {column} LIKE {param("%" + key + "%")} OR {whole} LIKE N'%' + {column} + N'%')";
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        string? Asked(string name) => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        int Number(string name, int fallback) => int.TryParse(request.Parameters.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        var typed = Typed(Asked(request.Parameters.GetValueOrDefault("text") ?? "text"));
        var key = SimilarNames.Key(typed);
        if (typed.Length < Number("min", 2) || key.Length == 0) return ([], 0);
        var field = request.Parameters.GetValueOrDefault("field") ?? "";
        var normalized = request.Parameters.GetValueOrDefault("normalized");
        if (RecordFields.Of(type, field) is null || normalized is not null && RecordFields.Of(type, normalized) is null) throw new GridQueryException("unknown name field");
        var hidden = type.HiddenFrom(request.Roles);
        if (hidden.Contains(field) || normalized is not null && hidden.Contains(normalized)) return ([], 0);

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        var where = request.Parameters.GetValueOrDefault("where") is { } whereText ? JsonNode.Parse(whereText) as JsonObject : null;
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, where, Asked, ct), request.UserName);
        if (normalized is not null) filter.Add(NarrowSql(RecordSql.Column(type, normalized), key, filter.Param));
        var stored = normalized is not null ? RecordSql.Column(type, normalized) : RecordSql.Column(type, field);
        var sql = $"SELECT TOP ({MaxCompared.ToString(CultureInfo.InvariantCulture)}) {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, field)}, {stored} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};";
        var read = (await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, ["id", "name", "stored"], ct))
            .Select(r => (Id: RecordLookups.Id(r["id"]), Name: EntityJson.Show(RecordValues.Shown(r["name"])), Stored: EntityJson.Show(RecordValues.Shown(r["stored"]))))
            .Where(r => r.Id is not null).ToList();
        var (exact, similar) = SimilarNames.Find(typed, read.Select(r => ((r.Id!.Value, r.Name), normalized is not null ? r.Stored : SimilarNames.Key(r.Stored))), Number("max", 10));
        static Dictionary<string, object?> Row((int Id, string Name) r, string match) => new(StringComparer.Ordinal) { ["id"] = r.Id, ["name"] = r.Name, ["match"] = match };
        var rows = exact.Select(r => Row(r, "Exact")).Concat(similar.Select(r => Row(r, "Similar"))).ToList();
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
