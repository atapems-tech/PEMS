using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The kept text of changes ("Name: old -> new", as the audit log and <see cref="RecordChanges"/> write it) in the words of the reader: each field by
/// its title, each value by its label. What is kept stays as it is; what is not known is shown as it was kept.</summary>
public static class RecordChangeTexts
{
    private const string Name = "[A-Za-z][A-Za-z0-9-]*", Masked = "[changed]";

    // the changes stand one after the other, parted by " | " (the audit log) or by a new line
    private static readonly Regex Change = new(
        $@"(?<=\A| \| |\n)(?<name>{Name}): (?:(?<masked>\[changed\])|(?<old>.*?) -> (?<new>.*?))(?=\z| \| {Name}: |\n{Name}: )",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>The kept text with each name and value as <paramref name="title"/> and <paramref name="word"/> (name, value) say it. Pure.</summary>
    public static string Say(string kept, Func<string, string> title, Func<string, string, string> word) => Change.Replace(kept, m =>
    {
        var (name, old, now) = (m.Groups["name"].Value, m.Groups["old"].Value, m.Groups["new"].Value);
        return $"{title(name)}: " + (m.Groups["masked"].Success ? word(name, Masked) : $"{word(name, old)} -> {word(name, now)}");
    });

    /// <summary>Writes into <paramref name="to"/> of each row the changes its column <paramref name="from"/> keeps of records of
    /// <paramref name="type"/>.</summary>
    public static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, IReadOnlyList<Dictionary<string, object?>> rows,
        string from, string to, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var language = DefinitionChanges.IsPersian(culture) ? "fa" : "en";
        var fields = Fields(type);
        var asked = rows.SelectMany(r => Change.Matches(r.GetValueOrDefault(from) as string ?? "")).Where(m => fields.ContainsKey(m.Groups["name"].Value))
            .ToLookup(m => fields[m.Groups["name"].Value], StringComparer.Ordinal);
        var words = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var field in asked)
        {
            var values = field.SelectMany(m => new[] { m.Groups["old"].Value, m.Groups["new"].Value }).Where(v => !IsNone(v))
                .Select(v => Called(type, field.Key, v));
            words[field.Key] = await RecordLookups.WordsAsync(services, db, type, field.Key, values, roles, userName, culture, ct);
        }

        string Word(string name, string value)
        {
            if (IsNone(value)) return "-";
            if (value == Masked) return In("record.valueChanged", language);
            if (fields.GetValueOrDefault(name) is not { } slug) return value;
            if (RecordFields.Of(type, slug)?.Type == "bool" && bool.TryParse(value, out var yes)) return In(yes ? "engine.yes" : "engine.no", language);
            return words[slug].GetValueOrDefault(Called(type, slug, value), value);
        }
        foreach (var row in rows)
            row[to] = row.GetValueOrDefault(from) is string kept
                ? Say(kept, name => TitleOf(type, fields.GetValueOrDefault(name), name, language), Word) : null;
    }

    private static bool IsNone(string value) => value is "" or "null";

    /// <summary>The fields of a model by the name its changes are kept under.</summary>
    private static Dictionary<string, string> Fields(RecordModel type)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in RecordFields.All(type))
            foreach (var name in RecordAudit.Names(type, field)) fields.TryAdd(name, field);
        return fields;
    }

    // a side table has columns the model does not know: a common one still has its standard title
    private static string TitleOf(RecordModel type, string? field, string name, string language)
        => field is not null ? DefaultTexts.In(RecordFields.Label(type, field), language)
            : Str(StandardTexts.Of(char.ToLowerInvariant(name[0]) + name[1..])?[language]) ?? name;

    // the log keeps what the column stores, the choices and statuses are named by what the model calls it
    private static string Called(RecordModel type, string field, string value)
        => type.Adopt?.Values.GetValueOrDefault(field)?.Values.FirstOrDefault(v => v.Value == value).Key ?? value;

    private static string In(string text, string language) => DefaultTexts.In(DefaultTexts.Text(text), language);
}
