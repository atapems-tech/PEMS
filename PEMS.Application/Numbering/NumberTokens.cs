using System.Globalization;
using System.Text;

namespace PEMS.Application.Numbering;

/// <summary>One part of a composed number pattern (<see cref="NumberTokens"/>).</summary>
/// <param name="Kind">text, date, id, field, tail, counter, code, user, random or seq.</param>
/// <param name="Text">The fixed text, the date part (yyyy, mm, jyyyy, jmm), the path of a field or tail, the counter type, or the matcher key.</param>
/// <param name="Width">The digits of a tail, the padding of a counter (0: none) or of the sequence, the characters of a random part.</param>
/// <param name="Mode">int for a field read as a whole number; digits or upper for a tail; the path a code reads (alternatives joined by |); the fallback text
/// of a user part.</param>
/// <param name="Scope">The parts of a counter's scope.</param>
/// <param name="Else">What a field part shows when it is empty, or a code part when no code fits and its text has no letter.</param>
public sealed record NumberPart(string Kind, string Text, int Width = 0, string? Mode = null, IReadOnlyList<NumberPart>? Scope = null, string? Else = null);

/// <summary>
/// the composed number patterns of the record engine. Fixed text (letters, digits, <c>- /. _: |</c>) with the date parts <c>{yyyy} {mm} {jyyyy} {jmm}</c> and
/// <c>{id}</c> (the id of the record), <c>{field:path}</c> (an own field, or <c>lookup.field</c> of the row a lookup points to; <c>{field:path:int}</c> reads a
/// text as a whole number when it is one, an empty one as 0), <c>{tail:path:N:digits|upper}</c> (the last N characters of the digits, or of the upper-cased
/// text, left-padded with 0; empty gives N zeros), <c>{counter:Type:scope}</c> (the next value of the platform counter <c>Type</c> for the scope, itself fixed
/// text with <c>{id}</c> and <c>{field:..}</c>; <c>:N</c> at its end pads it to N digits), <c>{code:matcher}</c> (the code a named matcher finds for the own
/// field of the same name, or <c>{code:matcher:path}</c> for another path; <c>path|path</c>: the first that has a value, up to four) and, only at the end,
/// <c>{seq:N}</c> (the next number among the rows of the same prefix) and, <c>{user:department.Code}</c> or <c>{user:department.Code:GEN}</c> (a code of the
/// department of the signed-in user's employee: the readable property of the department, made a code of upper-case letters and digits, at most
/// <see cref="UserCodeLength"/> long; none gives the fallback, else the number is refused; the counter's scope may hold it, with the date parts;
/// <c>{user:department.Code@sender-department:GEN}</c> takes the department the record names in that field, when it names one).
/// <c>{field:project.ProjectCode:code:GEN}</c> makes any path such a code, and <c>{jyyyy:received-date}</c> (each date part) reads a date field of the record
/// instead of today. <c>{random:16}</c> is that many characters nobody can guess (4 to 32, of <see cref="RandomAlphabet"/>), for a code that is printed or
/// handed out. <c>{field:path:else:GEN}</c> shows the text of the path as it is, and <c>GEN</c> when it is empty (also in a counter's scope);
/// <c>{code:matcher:path:letters:3:DOC}</c> takes the first 3 letters of the text, upper-cased, when no code of the list fits, and <c>DOC</c> when it has no
/// letter. Pure: it parses and composes; the engine gives the values.
/// </summary>
public static class NumberTokens
{
    public const int MaxLength = 400, MaxParts = 30, UserCodeLength = 10, MinRandom = 4, MaxRandom = 32;
    /// <summary>The characters of a random part: letters and digits that are not mistaken for one another when they are read or typed (no 0, O, 1, I,
    /// L).</summary>
    public const string RandomAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private static readonly HashSet<string> Dates = new(StringComparer.Ordinal) { "yyyy", "mm", "jyyyy", "jmm" };

    private static bool IsFixed(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '/' or '.' or '_' or ':' or '|';
    private static bool IsSegment(string s) => s.Length is > 0 and <= 64 && char.IsAsciiLetter(s[0]) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
    /// <summary>A path is one name or two joined by a dot (a lookup, then a field or property of its row).</summary>
    public static bool IsPath(string? path) => path is not null && path.Split('.') is { Length: 1 or 2 } parts && parts.All(IsSegment);

    /// <summary>The parts of <paramref name="pattern"/>; null with <paramref name="error"/> for one that is not a pattern.</summary>
    public static IReadOnlyList<NumberPart>? Parse(string? pattern, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(pattern) || pattern.Length > MaxLength) { error = $"A number pattern is a text of 1 to {MaxLength} characters."; return null; }
        var parts = Read(pattern, inScope: false, out error);
        if (parts is null) return null;
        if (parts.Count > MaxParts) { error = $"A number pattern has at most {MaxParts} parts."; return null; }
        if (parts.Take(parts.Count - 1).Any(p => p.Kind == "seq")) { error = "{seq:N} stands only at the end of a pattern."; return null; }
        if (!parts.Any(p => p.Kind is not ("text" or "date")))
            { error = "A number pattern has a part that differs per record: {seq:N}, {counter:..}, {field:..}, {tail:..}, {code:..}, {random:N} or {id}.";
                return null; }
        return parts;
    }

    /// <summary>Why <paramref name="pattern"/> is not a pattern, or null.</summary>
    public static string? Check(string? pattern) => Parse(pattern, out var error) is null ? error : null;

    private static List<NumberPart>? Read(string text, bool inScope, out string? error)
    {
        error = null;
        var parts = new List<NumberPart>();
        var fixedText = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{')
            {
                if (!IsFixed(text[i]))
                    { error = $"'{text[i]}' is not allowed in a number pattern (letters, digits and - / . _ : | between the tokens)."; return null; }
                fixedText.Append(text[i]);
                continue;
            }
            var depth = 1; var end = i + 1;
            for (; end < text.Length && depth > 0; end++) depth += text[end] == '{' ? 1 : text[end] == '}' ? -1 : 0;
            if (depth != 0) { error = "A '{' of the pattern is not closed."; return null; }
            if (fixedText.Length > 0) { parts.Add(new NumberPart("text", fixedText.ToString())); fixedText.Clear(); }
            if (Token(text[(i + 1)..(end - 1)], inScope, out error) is not { } part) return null;
            parts.Add(part);
            i = end - 1;
        }
        if (fixedText.Length > 0) parts.Add(new NumberPart("text", fixedText.ToString()));
        return parts;
    }

    private static NumberPart? Token(string token, bool inScope, out string? error)
    {
        error = null;
        if (token == "id") return new NumberPart("id", "id");
        var colon = token.IndexOf(':');
        var name = colon < 0 ? token : token[..colon];
        var rest = colon < 0 ? "" : token[(colon + 1)..];
        if (Dates.Contains(name) && IsSegment(rest)) return new NumberPart("date", name, Mode: rest);   // the date part of a date field of the record
        if (colon < 0 && Dates.Contains(name)) return new NumberPart("date", name);   // also in a counter's scope (a counter per year)
        var args = rest.Split(':');
        switch (name)
        {
            case "field" when args.Length is 1 or 2 && IsPath(args[0]) && (args.Length == 1 || args[1] == "int"):
                return new NumberPart("field", args[0], Mode: args.Length == 2 ? "int" : null);
            case "field" when args.Length == 3 && IsPath(args[0]) && args[1] == "code" && IsFallback(args[2]):
                return new NumberPart("field", args[0], Mode: "code:" + args[2]);
            case "field" when args.Length == 3 && IsPath(args[0]) && args[1] == "else" && IsFallback(args[2]):
                return new NumberPart("field", args[0], Else: args[2]);
            case "tail" when !inScope && args.Length == 3 && IsPath(args[0]) && args[1] is [>= '1' and <= '9'] && args[2] is "digits" or "upper":
                return new NumberPart("tail", args[0], args[1][0] - '0', args[2]);
            case "code" when !inScope && args.Length is 1 or 2 && IsSegment(args[0]) && (args.Length == 1 || AreAlternatives(args[1])):
                return new NumberPart("code", args[0], Mode: args.Length == 2 ? args[1] : args[0]);
            case "code" when !inScope && args.Length == 5 && IsSegment(args[0]) && AreAlternatives(args[1]) && args[2] == "letters"
                && args[3] is [>= '1' and <= '9'] && IsFallback(args[4]):
                return new NumberPart("code", args[0], args[3][0] - '0', args[1], Else: args[4]);
            case "user" when args.Length is 1 or 2 && IsUserPath(args[0]) && (args.Length == 1 || IsFallback(args[1])):
                return new NumberPart("user", args[0], Mode: args.Length == 2 ? args[1] : null);
            case "random" when !inScope && int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var length)
                && length is >= MinRandom and <= MaxRandom:
                return new NumberPart("random", "random", length);
            case "seq" when !inScope && rest is [>= '1' and <= '9']:
                return new NumberPart("seq", "seq", rest[0] - '0');
            case "counter" when !inScope && rest.IndexOf(':') is > 0 and var typeEnd:
            {
                var type = rest[..typeEnd]; var scope = rest[(typeEnd + 1)..]; var width = 0;
                if (scope is [.., ':', >= '1' and <= '9']) { width = scope[^1] - '0'; scope = scope[..^2]; }
                if (!IsSegment(type) || type.Contains('-') || scope.Length == 0) break;
                var scopeParts = Read(scope, inScope: true, out error);
                if (scopeParts is null) return null;
                return new NumberPart("counter", type, width, Scope: scopeParts);
            }
        }
        error = $"'{{{token}}}' is not a token of a number "
            + $"pattern{(inScope ? " (a counter's scope holds fixed text, the date parts, {id}, {field:..} and {user:..})" : "")}.";
        return null;
    }

    /// <summary>The path of a user part: the user's own <c>department</c> and one property of it (<c>department.Code</c>).</summary>
    public static bool IsUserPath(string? path) => path is not null && path.Split('@') is { Length: 1 or 2 } sides
        && (sides.Length == 1 || IsSegment(sides[1])) && sides[0].Split('.') is ["department", var property] && IsSegment(property);

    /// <summary>The two sides of a user part's path: the property of the department, and the record's own field that names the department when it holds one
    /// (<c>department.Code@sender-department</c>; null for none).</summary>
    public static (string Property, string? Field) UserPath(string path) => path.Split('@') is [var left, .. var rest]
        ? (left.Split('.')[1], rest.FirstOrDefault()) : (path, null);
    private static bool AreAlternatives(string paths) => paths.Split('|') is { Length: <= 4 } alternatives && alternatives.All(IsPath);
    private static bool IsFallback(string text) => text.Length is > 0 and <= UserCodeLength && text.All(char.IsAsciiLetterOrDigit);

    /// <summary>The code of a user part's raw text: upper-case letters and digits only, at most <see cref="UserCodeLength"/>; the fallback (null when there is
    /// none) for an empty result.</summary>
    public static string? UserCode(string? raw, string? fallback)
    {
        var code = new string((raw ?? "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray());
        if (code.Length > UserCodeLength) code = code[..UserCodeLength];
        return code.Length == 0 ? fallback : code;
    }

    /// <summary>The user parts of <paramref name="parts"/>, those in the scope of a counter too.</summary>
    public static IReadOnlyList<NumberPart> UserParts(IEnumerable<NumberPart> parts)
        => parts.SelectMany(p => p.Kind switch { "user" => [p], "counter" => UserParts(p.Scope!), _ => (IEnumerable<NumberPart>)[] }).ToList();

    /// <summary>The paths the parts read (fields, tails, codes and the scopes of counters), in order, each once.</summary>
    public static IReadOnlyList<string> Paths(IEnumerable<NumberPart> parts)
        => parts.SelectMany(p => p.Kind switch { "field" or "tail" => [p.Text], "date" when p.Mode is not null => [p.Mode], "code" => p.Mode!.Split('|'),
            "counter" => Paths(p.Scope!), _ => (IEnumerable<string>)[] }).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A text read as a whole number when it is one (<c>"03"</c> gives <c>"3"</c>), an empty one as <c>"0"</c>, any other text trimmed.</summary>
    public static string Int(string? text)
        => string.IsNullOrWhiteSpace(text) ? "0" : int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n.ToString(CultureInfo.InvariantCulture) : text.Trim();

    /// <summary>The last <paramref name="width"/> characters of the digits of a text, or of the upper-cased text without spaces, left-padded with 0.</summary>
    public static string Tail(string? text, int width, string mode)
    {
        var kept = mode == "digits" ? new string((text ?? "").Where(c => c is >= '0' and <= '9').ToArray())
            : new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        return kept.Length >= width ? kept[^width..] : kept.PadLeft(width, '0');
    }

    /// <summary>The first <paramref name="count"/> letters of a text, upper-cased; <paramref name="fallback"/> when it has no letter.</summary>
    public static string Letters(string? text, int count, string fallback)
        => new string((text ?? "").Where(char.IsLetter).Take(count).ToArray()).ToUpperInvariant() is { Length: > 0 } letters ? letters : fallback;

    private static readonly PersianCalendar Jalali = new();

    /// <summary>The value of a date part on <paramref name="now"/>.</summary>
    public static string Date(string part, DateTime now) => part switch
    {
        "yyyy" => now.Year.ToString("0000", CultureInfo.InvariantCulture),
        "mm" => now.Month.ToString("00", CultureInfo.InvariantCulture),
        "jyyyy" => Jalali.GetYear(now).ToString("0000", CultureInfo.InvariantCulture),
        _ => Jalali.GetMonth(now).ToString("00", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// The text of <paramref name="parts"/>: <paramref name="value"/> gives the text of a path (null or empty: none), <paramref name="id"/> the record's id,
    /// <paramref name="resolved"/> the value of a counter, a code or a random part (the engine asks them once, in order). A <c>seq</c> part is left to the
    /// caller (it ends the prefix).
    /// </summary>
    public static string Compose(IEnumerable<NumberPart> parts, DateTime now, string? id, Func<string, string?> value, Func<NumberPart, string?> resolved)
    {
        var text = new StringBuilder();
        foreach (var part in parts)
            text.Append(part.Kind switch
            {
                "text" => part.Text,
                "date" => Date(part.Text, part.Mode is { } field
                    && DateTime.TryParse(value(field), CultureInfo.InvariantCulture, DateTimeStyles.None, out var held) ? held : now),
                "id" => id ?? "",
                "field" when part.Mode?.StartsWith("code:", StringComparison.Ordinal) == true => UserCode(value(part.Text), part.Mode[5..]) ?? "",
                "field" => part.Mode == "int" ? Int(value(part.Text)) : (value(part.Text) ?? "").Trim() is { Length: > 0 } shown ? shown : part.Else ?? "",
                "tail" => Tail(value(part.Text), part.Width, part.Mode!),
                "counter" or "code" or "user" or "random" => resolved(part) ?? "",
                _ => "",
            });
        return text.ToString();
    }

    /// <summary>Stands for the counter's place in a number shape (<see cref="CounterMax"/>, <see cref="CounterLike"/>).</summary>
    public const string CounterMark = "\u0001";

    /// <summary>The highest counter value among <paramref name="existing"/> numbers that have <paramref name="shape"/> (the pattern's text with
    /// <see cref="CounterMark"/> where the counter stands); 0 when none.</summary>
    public static int CounterMax(string shape, IEnumerable<string?> existing)
    {
        var regex = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(shape).Replace(CounterMark, "(\\d+)") + "$");
        long max = 0;
        foreach (var text in existing)
            if (text is not null && regex.Match(text.Trim()) is { Success: true } m
                && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v > max) max = v;
        return (int)Math.Min(max, int.MaxValue);
    }

    /// <summary>A SQL LIKE pattern that finds the numbers of <paramref name="shape"/> (and maybe more: <see cref="CounterMax"/> decides).</summary>
    public static string CounterLike(string shape)
        => string.Join("%", shape.Split(CounterMark).Select(t => t.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]")));

    /// <summary>A counter value as its part shows it: as it is, or left-padded with 0 to the part's width.</summary>
    public static string Counter(NumberPart part, long value) => value.ToString(CultureInfo.InvariantCulture).PadLeft(part.Width, '0');
}
