using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PEMS.Application.Expressions;

public static partial class ExpressionCompiler
{
    /// <summary>The worked out arguments of one call, read as the kind the function needs; another kind is a "type" error that names the function.</summary>
    internal sealed class FunctionArgs(string name, List<object?> values, Eval.Run run)
    {
        public string Name => name;
        public List<object?> Values { get; } = values;
        public ExpressionContext Context => run.Ctx;
        public object? this[int i] => Values[i];

        public string Text(int i) => Text(Values[i]);
        public string Text(object? v) => v is null ? "" : v as string ?? throw Wrong($"{name} needs a text, not {Eval.Kind(v)}.");

        public double Number(int i) => Number(Values[i]);
        public double Number(object? v) => v is double d ? d : throw Wrong($"{name} needs a number, not {Eval.Kind(v)}.");

        /// <summary>The day a text starts with (<c>yyyy-MM-dd</c>); null when it starts with none.</summary>
        public DateTime? Date(int i) => Values[i] is string { Length: >= 10 } s
            && DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        /// <summary>A date-time, or a date (midnight); null when it is none.</summary>
        public DateTime? Moment(int i, DateTimeStyles styles = DateTimeStyles.None)
            => Values[i] is string { Length: >= 10 } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, styles, out var d) ? d : null;

        /// <summary>The number of decimals in the second argument, 0 when it is left out.</summary>
        public int Decimals()
        {
            var digits = Values.Count > 1 ? (int)Number(1) : 0;
            return digits is < 0 or > 6 ? throw Wrong($"{name} takes 0 to 6 digits.") : digits;
        }

        /// <summary>
        /// Where the text of the first argument fits the pattern of the second, null when there is no text. The plain pattern language the browser has too (\d
        /// and \w are ASCII), 100 ms at most;
        /// <paramref name="whole"/>: the whole text must fit.
        /// </summary>
        public Match? Fit(bool whole)
        {
            var pattern = Text(1);
            if (pattern.Length is 0 or > 200) throw Wrong($"{name} takes a pattern of 1 to 200 characters.");
            if (Values[0] is null) return null;
            try { return Regex.Match(Text(0), whole ? "^(?:" + pattern + ")$" : pattern, RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(100)); }
            catch (RegexMatchTimeoutException) { throw Wrong($"The pattern of {name} took too long.", "limit-steps"); }
            catch (ArgumentException) { throw Wrong($"The pattern of {name} is not a valid pattern."); }
        }

        /// <summary>A list of texts of the user root (user.roles, user.permissions); empty when the context has none.</summary>
        public IEnumerable<string> OfUser(string list)
            => Context.Roots.GetValueOrDefault("user") is IReadOnlyDictionary<string, object?> user && user.GetValueOrDefault(list) is IList texts
                ? texts.OfType<string>() : [];

        public ExpressionException Wrong(string message, string code = "type") => new(code, message);
    }

    /// <summary>One function of the language: how many arguments it takes and what it gives.</summary>
    internal sealed record Function(int Min, int Max, Func<FunctionArgs, object?> Run);

    /// <summary>The functions of the language. They are pure and culture-invariant; nothing in gives nothing out unless a line says otherwise.</summary>
    internal static class Functions
    {
        private const int Any = int.MaxValue;

        public static readonly Dictionary<string, Function> All = new(StringComparer.Ordinal)
        {
            // the evaluator answers these two itself: they work out only the arguments they need
            ["if"] = new(3, 3, a => a[0]), ["coalesce"] = new(1, Any, a => a[0]),
            ["pick"] = new(3, Any, a => a[0]),   // the parser reads it as ifs: pick(value, 'a', x, 'b', y, else)

            ["isEmpty"] = new(1, 1, a => a[0] is null || a[0] is string s && string.IsNullOrWhiteSpace(s) || a[0] is IList { Count: 0 }),
            ["len"] = new(1, 1, a => a[0] switch { null => 0d, string s => (double)s.Length, IList l => (double)l.Count,
                _ => throw a.Wrong($"len needs a text or a list, not {Eval.Kind(a[0])}.") }),
            ["contains"] = new(2, 2, a => a[0] is string s && a[1] is string part ? s.Contains(part, StringComparison.Ordinal)
                : Items(a[0]).Any(e => Eval.Equal(e, a[1]))),
            ["startsWith"] = new(2, 2, a => a[0] is string s && a[1] is string part && s.StartsWith(part, StringComparison.Ordinal)),
            ["endsWith"] = new(2, 2, a => a[0] is string s && a[1] is string part && s.EndsWith(part, StringComparison.Ordinal)),
            // every character (Unicode code point) is a letter, in any script
            ["isLetter"] = new(1, 1, a => a[0] is string { Length: > 0 } s && s.EnumerateRunes().All(Rune.IsLetter)),
            ["lower"] = OfText(s => s.ToLowerInvariant()),
            ["upper"] = OfText(s => s.ToUpperInvariant()),
            ["trim"] = OfText(s => s.Trim()),
            ["normalize"] = OfText(Normalize),
            ["sameText"] = new(2, 2, a => Plain(a.Text(0)) is { Length: > 0 } one && one == Plain(a.Text(1))),
            ["digits"] = OfText(s => string.Concat(s.Where(char.IsAsciiDigit))),
            // only the letters and digits (two codes compared without their separators)
            ["alphanumeric"] = OfText(s => string.Concat(s.Where(char.IsLetterOrDigit))),
            ["collapse"] = OfText(Collapse),
            ["plainText"] = OfText(HtmlText),   // the words of a rich text, without its tags
            ["text"] = new(1, 1, a => a[0] switch { null => "", bool b => b ? "true"
                : "false", double d => NumberText(d), string s => s, _ => throw a.Wrong($"text cannot show {Eval.Kind(a[0])}.") }),
            ["left"] = new(2, 2, a => a[0] is null ? null : a.Text(0)[..Taken(a)]),
            ["right"] = new(2, 2, a => a[0] is null ? null : a.Text(0)[^Taken(a)..]),
            ["padLeft"] = new(2, 3, PadLeft),
            ["replace"] = new(3, 3, Replace),
            // the text before the first separator; all of it when it has none
            ["before"] = new(2, 2, a => Parted(a, (whole, at, _) => at < 0 ? whole : whole[..at])),
            ["after"] = new(2, 2, a => Parted(a, (whole, at, length) => at < 0 ? "" : whole[(at + length)..])),   // the text after it; "" when it has none
            ["without"] = new(3, 3, Without),
            ["matches"] = new(2, 2, a => a.Fit(whole: true)?.Success),
            // the first part of the text that fits the pattern
            ["firstMatch"] = new(2, 2, a => a.Fit(whole: false) is { Success: true, Length: > 0 } hit ? hit.Value : null),
            ["isUrl"] = new(1, 1, a => a[0] is string { Length: > 0 } url && IsUrl(url)),
            // the distinct {{name}} tokens (letters only, as the letter templates read them) of one or more texts, in order of first use; a null text has none
            ["tokens"] = new(1, Any, a => a.Values.SelectMany(v => TokenPattern.Matches(a.Text(v)).Select(m => m.Groups[1].Value))
                .Distinct(StringComparer.Ordinal).ToList<object?>()),
            // fillTokens(text, 'Name', value, ...): each {{Name}} of the text (any case) as its value; a token without a value (null, or not named) stays as
            // typed. fillTokensHtml is the same for a rich text: the values are encoded, so what a user typed never becomes a tag
            ["fillTokens"] = new(3, Any, a => FillTokens(a, value => value)),
            ["fillTokensHtml"] = new(3, Any,
                a => FillTokens(a, value => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;")
                .Replace("'", "&#39;"))),

            ["number"] = new(1, 1, a => a[0] is string s ? Parsed(Normalize(s)) : a[0] as double?),
            ["round"] = new(1, 2, a => a[0] is null ? null : Rounded(a)),   // an exact half goes away from zero
            ["roundEven"] = new(1, 2, a => a[0] is null ? null : Rounded(a, toEven: true)),   // to the even neighbour
            ["grouped"] = new(1, 2, Grouped),
            ["abs"] = new(1, 1, a => a[0] is null ? null : Math.Abs(a.Number(0))),
            ["min"] = new(1, Any, a => Extreme(a, texts => texts.First(), numbers => numbers.Min())),
            ["max"] = new(1, Any, a => Extreme(a, texts => texts.Last(), numbers => numbers.Max())),
            ["sum"] = new(1, 1, a => a[0] is IList list ? list.Cast<object?>().Where(e => e is not null).Sum(e => a.Number(e)) : null),
            ["except"] = new(2, 2, Except),

            ["today"] = new(0, 0, a => Iso(a.Context.Now)),
            ["now"] = new(0, 0, a => IsoTime(a.Context.Now)),
            ["year"] = new(1, 1, a => (double?)a.Date(0)?.Year), ["month"] = new(1, 1, a => (double?)a.Date(0)?.Month),
                ["day"] = new(1, 1, a => (double?)a.Date(0)?.Day),
            ["jalaliYear"] = OfJalali((calendar, d) => calendar.GetYear(d)), ["jalaliMonth"] = OfJalali((calendar, d) => calendar.GetMonth(d)),
                ["jalaliDay"] = OfJalali((calendar, d) => calendar.GetDayOfMonth(d)),
            ["addDays"] = new(2, 2, a => a.Date(0) is { } d && a[1] is double days ? Iso(d.AddDays(days)) : null),
            ["diffDays"] = new(2, 2, a => (a.Date(0) - a.Date(1))?.TotalDays),
            ["dueState"] = new(2, 2, DueState),
            ["addWorkingDays"] = new(2, 3, AddWorkingDays),
            // a date-time, or a date, plus hours (fractions allowed)
            ["addHours"] = new(2, 2, a => a.Moment(0) is { } d && a[1] is double hours ? IsoTime(d.AddHours(hours)) : null),
            ["diffHours"] = new(2, 2, a => (a.Moment(0) - a.Moment(1))?.TotalHours),   // as diffDays, with the time of day (a date = midnight)
            // the date-time read as universal time, in the time of the server (the engine keeps the times of the flow history universal); a date alone is none
            ["localTime"] = new(1, 1, a => a[0] is string { Length: > 10 } && a.Moment(0, DateTimeStyles.AssumeUniversal) is { } local ? IsoTime(local) : null),

            ["hasRole"] = new(1, 1, a => a[0] is string role && a.OfUser("roles").Contains(role, StringComparer.Ordinal)),
            ["hasPermission"] = new(1, 1, a => a[0] is string permission
                && (a.Context.Permissions ?? a.OfUser("permissions")).Contains(permission, StringComparer.Ordinal)),
        };

        private static readonly Regex TokenPattern = new(@"\{\{\s*([A-Za-z]+)\s*\}\}", RegexOptions.CultureInvariant);

        /// <summary>A function of one text; null gives null.</summary>
        /// <summary>The state of a due date: its day is past, comes within the days of the second argument, or later.</summary>
        private static object DueState(FunctionArgs a)
        {
            if (a.Date(0) is not { } due) return "Unknown";
            var today = a.Context.Now.Date;
            return due < today ? "Overdue" : a[1] is double days && due <= today.AddDays(days) ? "DueSoon" : "OK";
        }

        private static string Plain(string text) => text.Trim().ToLowerInvariant();

        private static Function OfText(Func<string, string> give) => new(1, 1, a => a[0] is null ? null : give(a.Text(0)));

        private static Function OfJalali(Func<PersianCalendar, DateTime, double> part)
            => new(1, 1, a => a.Date(0) is { } d ? part(new PersianCalendar(), d) : null);

        private static IEnumerable<object?> Items(object? list) => (list as IList)?.Cast<object?>() ?? [];

        private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string IsoTime(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

        private static string NumberText(double d) => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture)
            : d.ToString("R", CultureInfo.InvariantCulture);

        private static double? Parsed(string s) => Regex.IsMatch(s, @"^-?\d+(\.\d+)?$") ? double.Parse(s, CultureInfo.InvariantCulture) : null;

        private static string Collapse(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static double Rounded(FunctionArgs a, bool toEven = false)
        {
            var scale = Math.Pow(10, a.Decimals());
            var x = a.Number(0);
            return toEven ? Math.Round(x * scale, MidpointRounding.ToEven) / scale : Math.Sign(x) * Math.Floor(Math.Abs(x) * scale + 0.5) / scale;
        }

        /// <summary>1234567.5 -> "1,234,568"; the second argument is the number of decimals, rounded as round does.</summary>
        private static string? Grouped(FunctionArgs a)
        {
            if (a[0] is null) return null;
            var places = a.Decimals();
            if (Math.Abs(a.Number(0)) >= 1e15) throw a.Wrong("grouped takes a number below 1e15.");
            return (Rounded(a) + 0d).ToString("N" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);   // + 0: no "-0"
        }

        /// <summary>Of texts, so of dates too, the first or the last in the order "&lt;" uses; else of numbers. Nulls are passed over.</summary>
        private static object? Extreme(FunctionArgs a, Func<IEnumerable<string>, string> ofTexts, Func<List<double>, double> ofNumbers)
        {
            var given = a.Values.Where(v => v is not null).ToList();
            if (given.Count == 0) return null;
            return given.All(v => v is string) ? ofTexts(given.Cast<string>().Order(StringComparer.Ordinal))
                : ofNumbers(given.Select(v => a.Number(v)).ToList());
        }

        /// <summary>The items of the first list that are not in the second (== equality; null is an empty list): "the tokens that are not allowed".</summary>
        private static object Except(FunctionArgs a)
        {
            if (a[0] is not (null or IList) || a[1] is not (null or IList))
                throw a.Wrong($"except needs two lists, not {Eval.Kind(a[0])} and {Eval.Kind(a[1])}.");
            return Items(a[0]).Where(e => !Items(a[1]).Any(k => Eval.Equal(e, k))).ToList();
        }

        /// <summary>Every day counts but the weekly day off (the third argument, 'friday' when left out); the day itself is not counted.</summary>
        private static string? AddWorkingDays(FunctionArgs a)
        {
            var off = a.Values.Count > 2 && a[2] is not null ? a.Text(2) : "friday";
            if (!Enum.TryParse<DayOfWeek>(off, true, out var dayOff) || !Enum.IsDefined(dayOff) || off.Any(char.IsDigit))
                throw a.Wrong($"addWorkingDays needs a day of the week as its day off, not '{off}'.");
            if (a.Date(0) is not { } day || a[1] is not double count) return null;
            if (count != Math.Floor(count) || count < 0 || count > 3660) throw a.Wrong("addWorkingDays takes a whole number of days from 0 to 3660.");
            for (var added = 0; added < (int)count;)
            {
                day = day.AddDays(1);
                if (day.DayOfWeek != dayOff) added++;
            }
            return Iso(day);
        }

        /// <summary>How many characters left and right take: the second argument, at most the whole text.</summary>
        private static int Taken(FunctionArgs a) => (int)Math.Clamp(Math.Floor(a.Number(1)), 0, a.Text(0).Length);

        private static string? PadLeft(FunctionArgs a)
        {
            if (a[0] is null) return null;
            var width = a.Number(1);
            var pad = a.Values.Count > 2 ? a.Text(2) : " ";
            if (width != Math.Floor(width) || width < 0 || width > 200 || pad.Length != 1)
                throw a.Wrong("padLeft takes a width from 0 to 200 and one character.");
            return a.Text(0).PadLeft((int)width, pad[0]);
        }

        /// <summary>Every occurrence of the second text in the first becomes the third (ordinal, case counts); an empty search text changes nothing.</summary>
        private static string? Replace(FunctionArgs a)
        {
            if (a[0] is null) return null;
            var (whole, find) = (a.Text(0), a.Text(1));
            return find.Length == 0 ? whole : whole.Replace(find, a.Text(2), StringComparison.Ordinal);
        }

        /// <summary>A part of the first argument from where its first separator (the second argument) is, -1 when it has none, and the length of the
        /// separator.</summary>
        private static string? Parted(FunctionArgs a, Func<string, int, int, string> part)
        {
            if (a[0] is null) return null;
            var (whole, separator) = (a.Text(0), a.Text(1));
            return part(whole, separator.Length == 0 ? -1 : whole.IndexOf(separator, StringComparison.Ordinal), separator.Length);
        }

        /// <summary>The text without every part from a start mark to its end mark (a part inside a part belongs to it), each replaced by a space.</summary>
        private static string? Without(FunctionArgs a)
        {
            if (a[0] is null) return null;
            var (whole, from, to) = (a.Text(0), a.Text(1), a.Text(2));
            if (from.Length == 0 || to.Length == 0) return whole;
            var kept = new StringBuilder();
            for (int i = 0, depth = 0; i < whole.Length;)
            {
                if (string.CompareOrdinal(whole, i, from, 0, from.Length) == 0) { if (depth++ == 0) kept.Append(' '); i += from.Length; }
                else if (depth > 0 && string.CompareOrdinal(whole, i, to, 0, to.Length) == 0) { depth--; i += to.Length; }
                else { if (depth == 0) kept.Append(whole[i]); i++; }
            }
            return kept.ToString();
        }

        private static string? FillTokens(FunctionArgs a, Func<string, string> written)
        {
            if (a[0] is null) return null;
            if (a.Values.Count % 2 == 0) throw a.Wrong($"{a.Name} needs a text and then pairs of a name and a value.", "arity");
            var fills = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < a.Values.Count; i += 2) if (a[i + 1] is not null) fills[a.Text(i)] = a.Text(i + 1);
            return TokenPattern.Replace(a.Text(0), m => fills.TryGetValue(m.Groups[1].Value, out var fill) ? written(fill) : m.Value);
        }

        private static bool IsUrl(string url)
            => url == url.Trim() && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0
                && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        private static readonly HashSet<string> InlineTags = new(StringComparer.OrdinalIgnoreCase) { "a", "b", "i", "u", "s", "em", "strong", "span", "font",
            "sub", "sup", "small", "mark", "code" };

        private static string TagName(ReadOnlySpan<char> tag)
        {
            var name = tag.TrimStart('/');
            var end = name.IndexOfAny(" \t\r\n/");
            return (end < 0 ? name : name[..end]).ToString();
        }

        /// <summary>The words of a rich text: a block tag (p, div, li, br ...) is a space and a tag inside a line (b, span, a ...) is nothing, the entities an
        /// editor writes are their characters, white space is one space.</summary>
        private static string HtmlText(string html)
        {
            var text = new StringBuilder(html.Length);
            var inTag = false;
            var start = 0;
            var last = html.LastIndexOf('>');
            for (var i = 0; i < html.Length; i++)
            {
                if (inTag) { if (html[i] == '>') { inTag = false; if (!InlineTags.Contains(TagName(html.AsSpan(start, i - start)))) text.Append(' '); } }
                else if (html[i] == '<' && i < last) { inTag = true; start = i + 1; }
                else text.Append(html[i]);
            }
            return Collapse(text.Replace("&nbsp;", " ").Replace("&#160;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"")
                .Replace("&#39;", "'").Replace("&amp;", "&").ToString());
        }

        private static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                if (ch == 'ي' || ch == 'ى') sb.Append('ی');
                else if (ch == 'ك') sb.Append('ک');
                else if (ch is 'ـ' or '‌' or '​' or '‍') continue;
                else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
                else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
                else sb.Append(ch);
            }
            var t = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            return t.ToLowerInvariant();
        }
    }
}
