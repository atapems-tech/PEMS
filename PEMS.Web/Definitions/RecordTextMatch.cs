using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): record-text-match, the rows of a model that a typed free text names. A coded reference list (a class, a category, a commodity) has a code and a standard
// name; a user types a description that starts with the name or carries the code. The source answers the one row the text names for certain, or the rows it may mean, never a guess.
//   { "kind": "grid", "provider": "record-text-match", "parameters": {
//       "recordType": "example.class", "where": { "is-active": true }, "code": "code", "name": "description",
//       "text": "text", "codePattern": "IR\\d{3,}", "label": "{code} - {name}", "max": 10 } }
//   "text" names the request parameter that carries the typed text (default "text"); it is cut to MaxText characters. No text, no row.
//   Rules, in this order (TextRowMatcher):
//     1. a code: a token that fits "codePattern" anywhere in the text (no letter or digit on either side), or any code of the list written in brackets "NAME(CODE)". A bare numeric or
//        mixed code without brackets is never read (it may be a size). One code: that row. Several: all of them, to pick from. A code that disagrees with the name at the start: both.
//     2. the longest name that starts the text, ending at a word boundary; a comma and a space are the same. Names that differ only by the separator: the separator as typed decides,
//        else all of them. A longer name of the list that the text begins but does not finish ("PIPE BENT ..." against "PIPE,BENT METALLIC"): the row and those, to pick from.
//     3. every word of a name of two words or more stands in the text: suggestions only, never the one row.
//   Rows: id, code, name, label (the template over {code} and {name}), status ("resolved" for the one row, else "candidate") and reason (Code, NamePrefix, CodeAmbiguous,
//   CodeNameConflict, NameAmbiguous, PartialChild, Keywords). At most "max" rows (1 to 50, default 10). The rows are read under the model's read right and row access; a field hidden
//   from the reader reads empty, so nothing is matched on it.

/// <summary>One row of a coded reference list: its id, its code and its standard name.</summary>
public sealed record TextRow(int Id, string Code, string Name);

public enum TextMatchStatus { None, Resolved, Ambiguous }

/// <summary>What a text names: the one row (<see cref="Resolved"/>), or the rows it may mean (<see cref="Candidates"/>), with the rule that decided (<see cref="Reason"/>).</summary>
public sealed class TextMatch
{
    public TextMatchStatus Status { get; init; }
    public string Reason { get; init; } = "None";
    public TextRow? Resolved { get; init; }
    public IReadOnlyList<TextRow> Candidates { get; init; } = [];
}

/// <summary>The rules of <c>record-text-match</c> over a list held in memory (see the head of the file). Pure.</summary>
public sealed class TextRowMatcher
{
    public const int MaxTextLength = 1000;
    public const int MaxCandidates = 10;
    private static readonly TimeSpan PatternTime = TimeSpan.FromMilliseconds(100);

    // a code in brackets "NAME(CODE)": a token that equals one of the codes of the list
    private static readonly Regex BracketCode = new(@"\(([A-Z0-9][A-Z0-9._\-]{2,29})\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Tokens = new(@"[A-Z0-9]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private sealed record Entry(TextRow Row, string Name, string Flat, string[] Tokens);

    private readonly Dictionary<string, TextRow> _byCode = new(StringComparer.Ordinal);
    private readonly List<Entry> _entries = [];
    private readonly Regex? _freeCode;
    private readonly int _max;

    /// <param name="codePattern">The form of a code that is read anywhere in the text (a regular expression over the upper-case text); null: only codes in brackets are read.</param>
    public TextRowMatcher(IEnumerable<TextRow> rows, string? codePattern = null, int max = MaxCandidates)
    {
        _max = Math.Clamp(max, 1, 50);
        _freeCode = string.IsNullOrEmpty(codePattern) ? null : new Regex("(?<![A-Z0-9])(?:" + codePattern + ")(?![A-Z0-9])", RegexOptions.CultureInvariant, PatternTime);
        foreach (var row in rows)
        {
            var code = Normalize(row.Code);
            if (code.Length > 0) _byCode.TryAdd(code, row);
            var name = Normalize(row.Name);
            if (name.Length > 0) _entries.Add(new Entry(row, name, Flat(name), Tokens.Matches(name).Select(m => m.Value).ToArray()));
        }
    }

    /// <summary>Whether <paramref name="pattern"/> may be a <c>codePattern</c>: a regular expression of at most 200 characters.</summary>
    public static bool IsPattern(string? pattern)
    {
        if (pattern is not { Length: > 0 and <= 200 }) return false;
        try { _ = new Regex(pattern, RegexOptions.CultureInvariant, PatternTime); return true; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>The text as it is compared: upper case, Persian and Arabic digits as Latin ones, one space for any white space, no space around a comma, no joiner or direction mark.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var raw in s)
        {
            var ch = raw;
            if (ch >= '۰' && ch <= '۹') ch = (char)('0' + (ch - '۰'));
            else if (ch >= '٠' && ch <= '٩') ch = (char)('0' + (ch - '٠'));
            else if (ch == '،' || ch == '，') ch = ',';
            else if (ch is '‌' or '‍' or '‎' or '‏' or '­') continue;
            else if (ch == 'ي') ch = 'ی';
            else if (ch == 'ك') ch = 'ک';
            else if (char.IsWhiteSpace(ch)) ch = ' ';
            sb.Append(char.ToUpperInvariant(ch));
        }
        var t = Regex.Replace(sb.ToString(), @"\s*,\s*", ",");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>A comma and a space are the same (the list writes "ELBOW,GENERIC", the user "ELBOW GENERIC").</summary>
    private static string Flat(string normalized) => Regex.Replace(normalized.Replace(',', ' '), @"\s+", " ").Trim();

    public TextMatch Resolve(string? typed)
    {
        var text = Normalize(typed);
        if (text.Length == 0) return None();
        if (text.Length > MaxTextLength) text = text[..MaxTextLength];

        // 1) a code
        var coded = BracketCode.Matches(text).Select(x => (x.Index, Code: x.Groups[1].Value));
        if (_freeCode is not null)
        {
            try { coded = _freeCode.Matches(text).Select(x => (x.Index, Code: x.Value)).ToList().Concat(coded); }
            catch (RegexMatchTimeoutException) { }   // a pattern that runs too long reads no free code
        }
        var found = new List<TextRow>();
        foreach (var m in coded.OrderBy(x => x.Index))
            if (_byCode.TryGetValue(m.Code, out var hit) && found.All(f => f.Id != hit.Id)) found.Add(hit);

        // the name at the start of the text (the longest, at a word boundary)
        var flatText = Flat(text);
        var flatPrefix = _entries.Where(e => StartsWithWord(flatText, e.Flat)).ToList();
        List<Entry>? nameGroup = null;
        List<Entry>? nameAmbiguous = null;
        if (flatPrefix.Count > 0)
        {
            var longest = flatPrefix.Max(e => e.Flat.Length);
            var f = flatPrefix.Where(e => e.Flat.Length == longest).ToList();
            if (f.Count == 1) nameGroup = f;
            else
            {
                var exact = f.Where(e => StartsWithWord(text, e.Name)).ToList();
                if (exact.Count == 1) nameGroup = exact; else nameAmbiguous = f;
            }
        }

        if (found.Count > 1) return Ambiguous("CodeAmbiguous", found);
        if (found.Count == 1)
        {
            // the code and the name at the start must agree; when they do not, the user picks
            var named = nameGroup ?? nameAmbiguous;
            if (named != null && named.All(e => e.Row.Id != found[0].Id))
                return Ambiguous("CodeNameConflict", new[] { found[0] }.Concat(named.Select(e => e.Row)).ToList());
            return new TextMatch { Status = TextMatchStatus.Resolved, Reason = "Code", Resolved = found[0] };
        }

        // 2) the name
        if (nameAmbiguous != null) return Ambiguous("NameAmbiguous", nameAmbiguous.Select(e => e.Row).ToList());
        if (nameGroup != null)
        {
            var matched = nameGroup[0];
            var children = PartialChildren(flatText, matched);
            if (children.Count > 0) return Ambiguous("PartialChild", new[] { matched.Row }.Concat(children).ToList());
            return new TextMatch { Status = TextMatchStatus.Resolved, Reason = "NamePrefix", Resolved = matched.Row };
        }

        // 3) the words of a name: suggestions only
        var textTokens = new HashSet<string>(Tokens.Matches(text).Select(m => m.Value), StringComparer.Ordinal);
        var keyword = _entries.Where(e => e.Tokens.Length >= 2 && e.Tokens.All(textTokens.Contains))
            .OrderByDescending(e => e.Tokens.Length).ThenByDescending(e => e.Name.Length).ThenBy(e => e.Row.Code, StringComparer.Ordinal)
            .Select(e => e.Row).Take(_max).ToList();
        return keyword.Count > 0 ? Ambiguous("Keywords", keyword) : None();
    }

    /// <summary>The text starts with the name and the next character is no letter or digit.</summary>
    private static bool StartsWithWord(string text, string name)
        => text.StartsWith(name, StringComparison.Ordinal) && (text.Length == name.Length || !char.IsLetterOrDigit(text[name.Length]));

    /// <summary>The longer names "NAME xxx" whose next word is the next word of the text, while the text does not hold the whole of them.</summary>
    private List<TextRow> PartialChildren(string flatText, Entry matched)
    {
        var rest = flatText[matched.Flat.Length..];
        if (!rest.StartsWith(' ')) return [];
        var firstWord = Tokens.Match(rest).Value;
        if (firstWord.Length == 0) return [];
        var childPrefix = matched.Flat + " ";
        return _entries.Where(e => e.Flat.StartsWith(childPrefix, StringComparison.Ordinal) && Tokens.Match(e.Flat[childPrefix.Length..]).Value == firstWord)
            .OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => e.Row).Take(Math.Max(1, _max - 1)).ToList();
    }

    private static TextMatch None() => new() { Status = TextMatchStatus.None, Reason = "None" };

    private TextMatch Ambiguous(string reason, IReadOnlyList<TextRow> candidates)
        => new() { Status = TextMatchStatus.Ambiguous, Reason = reason, Candidates = candidates.Take(_max).ToList() };
}

/// <summary>The rows of a model that a typed text names (see the head of the file).</summary>
public sealed class RecordTextMatchProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxRows = 20000;
    public const string DefaultLabel = "{code} - {name}";
    public string Key => "record-text-match";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "recordType", "where", "code", "name", "text", "codePattern", "label", "max" };

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record-text-match."));
        if (parameters["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        foreach (var k in new[] { "code", "name" })
            if (!RecordSql.IsName(EntityJson.Str(parameters[k]))) errors.Add(new("/" + k, "required", "Def_Err_Required", $"{k} names the field that holds the {k} of a row."));
        if (parameters["text"] is { } text && !(EntityJson.Str(text) is { } textName && RecordLookups.ColumnName.IsMatch(textName)))
            errors.Add(new("/text", "wrong-type", "Def_Err_Type", "text names the request parameter that carries the typed text (letters and digits)."));
        if (parameters["codePattern"] is { } pattern && !TextRowMatcher.IsPattern(EntityJson.Str(pattern)))
            errors.Add(new("/codePattern", "wrong-type", "Def_Err_Type", "codePattern is a regular expression of at most 200 characters: the form of a code that is read anywhere in the text."));
        if (parameters["label"] is { } label && EntityJson.Str(label) is not { Length: > 0 and <= 100 })
            errors.Add(new("/label", "wrong-type", "Def_Err_Type", "label is a template over {code} and {name}."));
        if (parameters["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= 50)) errors.Add(new("/max", "range", "Def_Err_Range", "max is a whole number from 1 to 50."));
        return errors;
    }

    /// <summary>The rows of a match: the one row as "resolved", else every candidate; the label is the template with {code} and {name} filled.</summary>
    public static List<Dictionary<string, object?>> Rows(TextMatch match, string? label)
    {
        var template = string.IsNullOrEmpty(label) ? DefaultLabel : label;
        Dictionary<string, object?> Row(TextRow r, string status) => new(StringComparer.Ordinal)
        {
            ["id"] = r.Id, ["code"] = r.Code, ["name"] = r.Name, ["label"] = template.Replace("{code}", r.Code, StringComparison.Ordinal).Replace("{name}", r.Name, StringComparison.Ordinal),
            ["status"] = status, ["reason"] = match.Reason,
        };
        return match.Resolved is { } one ? [Row(one, "resolved")] : match.Candidates.Select(c => Row(c, "candidate")).ToList();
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
        var typed = Asked(request.Parameters.GetValueOrDefault("text") ?? "text");
        if (string.IsNullOrWhiteSpace(typed)) return ([], 0);
        if (typed.Length > TextRowMatcher.MaxTextLength) typed = typed[..TextRowMatcher.MaxTextLength];
        var code = request.Parameters.GetValueOrDefault("code") ?? "";
        var name = request.Parameters.GetValueOrDefault("name") ?? "";
        if (RecordFields.Of(type, code) is null || RecordFields.Of(type, name) is null) throw new GridQueryException("unknown code or name field");
        var hidden = type.HiddenFrom(request.Roles);
        if (hidden.Contains(code) || hidden.Contains(name)) return ([], 0);

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        var where = request.Parameters.GetValueOrDefault("where") is { } whereText ? JsonNode.Parse(whereText) as JsonObject : null;
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, where, Asked, ct), request.UserName);
        var sql = $"SELECT TOP ({MaxRows.ToString(CultureInfo.InvariantCulture)}) {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, code)}, {RecordSql.Column(type, name)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};";
        var list = (await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, ["id", "code", "name"], ct))
            .Select(r => (Id: RecordLookups.Id(r["id"]), Code: EntityJson.Show(RecordValues.Shown(r["code"])), Name: EntityJson.Show(RecordValues.Shown(r["name"]))))
            .Where(r => r.Id is not null).Select(r => new TextRow(r.Id!.Value, r.Code, r.Name));
        var max = int.TryParse(request.Parameters.GetValueOrDefault("max"), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : TextRowMatcher.MaxCandidates;
        var rows = Rows(new TextRowMatcher(list, request.Parameters.GetValueOrDefault("codePattern"), max).Resolve(typed), request.Parameters.GetValueOrDefault("label"));
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
