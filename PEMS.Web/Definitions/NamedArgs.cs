using System.Collections;
using System.Globalization;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1321: the arguments and rows of the named functions and named queries, read and written by the rules the old service operations had (operation.invoke and the operation
// providers), so a call moved from an operation to a function or a query takes and gives the same values: an argument is the text of a form field, a literal or a value of the context,
// converted to the type the code asks (EntityJson.Convert); a number that is not given is refused as required, a text that is not given is null, a checkbox that is not given is false; a row
// is the object's simple properties by name, the first letter lower-case.

/// <summary>
/// An argument of a named function or query that is missing or does not fit its type: the call is refused with the old operation's words. SCRUM-1320 (joined in train 7): it is an
/// <see cref="InvalidOperationException"/>, as a business refusal of a read or a write, so a choices source gives no choices for it.
/// </summary>
public sealed class NamedArgException(string name, bool missing)
    : InvalidOperationException(missing ? $"'{name}' is required." : $"The value of '{name}' is not valid.")
{
    public string Name { get; } = name;
    public bool Missing { get; } = missing;

    /// <summary>The refusal in both languages, word for word as operation.invoke gave it.</summary>
    public TranslatableText Text => Missing
        ? TranslatableText.Of(("en", $"'{Name}' is required."), ("fa", $"«{Name}» الزامی است."))
        : TranslatableText.Of(("en", $"The value of '{Name}' is not valid."), ("fa", $"مقدار «{Name}» معتبر نیست."));
}

/// <summary>The typed arguments of a named function (<see cref="NamedFunctionCall.Record"/>) or a named query (<see cref="NamedQueryCall.Args"/>).</summary>
public static class NamedArgs
{
    /// <summary>
    /// The argument <paramref name="name"/> as <typeparamref name="T"/>: a value that does not fit throws <see cref="NamedArgException"/> (invalid); a number, date or other value type that is not
    /// nullable and not given throws it too (required), unless it is a bool (a checkbox that is not ticked is false). A text that is not given is null.
    /// </summary>
    public static T Get<T>(IReadOnlyDictionary<string, object?> input, string name) => Convert<T>(name, Text(input.GetValueOrDefault(name)));

    /// <summary><see cref="Get{T}(IReadOnlyDictionary{string, object?}, string)"/> over the text arguments of a named query.</summary>
    public static T Get<T>(IReadOnlyDictionary<string, string?> input, string name) => Convert<T>(name, input.GetValueOrDefault(name));

    /// <summary>The argument as <typeparamref name="T"/>, or <paramref name="fallback"/> when it is not given (an optional argument of the old operation, with its default).</summary>
    public static T Get<T>(IReadOnlyDictionary<string, object?> input, string name, T fallback)
        => string.IsNullOrWhiteSpace(Text(input.GetValueOrDefault(name))) ? fallback : Get<T>(input, name);

    /// <summary><see cref="Get{T}(IReadOnlyDictionary{string, object?}, string, T)"/> over the text arguments of a named query.</summary>
    public static T Get<T>(IReadOnlyDictionary<string, string?> input, string name, T fallback)
        => string.IsNullOrWhiteSpace(input.GetValueOrDefault(name)) ? fallback : Get<T>(input, name);

    /// <summary>
    /// SCRUM-1320: the value <paramref name="name"/> as <typeparamref name="T"/>, as a read or write operation converted its arguments (EntityJson.Convert: Persian digits, invariant numbers and
    /// dates): an empty value is null, or the default of a value type (no "required" refusal); a value that does not fit throws <see cref="NamedArgException"/> (invalid).
    /// </summary>
    public static T? Value<T>(IReadOnlyDictionary<string, string?> values, string name)
    {
        var converted = EntityJson.Convert(typeof(T), values.GetValueOrDefault(name));
        if (converted is EntityJson.NotConvertible) throw new NamedArgException(name, missing: false);
        return converted is null ? default : (T)converted;
    }

    /// <summary>SCRUM-1320: a list of whole numbers posted as one comma separated text (a checkbox group), as a write operation's list of ids; a part that is no number is invalid.</summary>
    public static List<int> Ids(IReadOnlyDictionary<string, string?> values, string name)
    {
        var ids = new List<int>();
        foreach (var part in (values.GetValueOrDefault(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(FormEngine.NormalizeDigits(part), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) ids.Add(id);
            else throw new NamedArgException(name, missing: false);
        return ids;
    }

    /// <summary>
    /// SCRUM-1320: the input of a named function (<see cref="NamedFunctionCall.Record"/>) as text, the way a posted form gives it: a text as it is, another value shown as text; an uploaded
    /// file (<see cref="NamedFunctionFile"/>) is left out (<see cref="Files"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Texts(IReadOnlyDictionary<string, object?> input)
        => input.Where(kv => kv.Value is not NamedFunctionFile).ToDictionary(kv => kv.Key, kv => Text(kv.Value), StringComparer.Ordinal);

    /// <summary>SCRUM-1320: the uploaded files of a named function's input, by argument name.</summary>
    public static IReadOnlyDictionary<string, NamedFunctionFile> Files(IReadOnlyDictionary<string, object?> input)
        => input.Where(kv => kv.Value is NamedFunctionFile).ToDictionary(kv => kv.Key, kv => (NamedFunctionFile)kv.Value!, StringComparer.Ordinal);

    /// <summary>The text arguments of a named query as the input of <see cref="ICodePermission.Permission"/>.</summary>
    public static IReadOnlyDictionary<string, object?> Input(IReadOnlyDictionary<string, string?> args)
        => args.ToDictionary(a => a.Key, a => (object?)a.Value, StringComparer.Ordinal);

    private static string? Text(object? value) => value switch { null => null, string s => s, _ => EntityJson.Show(value) };

    private static T Convert<T>(string name, string? text)
    {
        var converted = EntityJson.Convert(typeof(T), text);
        if (converted is EntityJson.NotConvertible) throw new NamedArgException(name, missing: false);
        var plainValue = typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null && typeof(T) != typeof(bool);
        if (plainValue && string.IsNullOrWhiteSpace(text)) throw new NamedArgException(name, missing: true);
        return converted is null ? default! : (T)converted;
    }
}

/// <summary>The rows of a named query, made from the objects the code produced, and narrowed by the grid's quick search and column filters as the operation grid did.</summary>
public static class NamedRows
{
    /// <summary>One row per item: its simple properties (text, numbers, dates, bools, enums; computed ones too) by name with the first letter lower-case; a text or a number is a row with <c>value</c>.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Of(IEnumerable? items)
        => items is null ? [] : items.Cast<object?>().Select(Row).ToList();

    /// <summary>
    /// SCRUM-1320: the rows of an answer object, as a read operation gave them: one row per item of a list, a text or a number as a row with a <c>value</c> column, and one object (or one
    /// row already made) as one row.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows(object? answer)
        => answer switch
        {
            null => [],
            string or IReadOnlyDictionary<string, object?> => [Row(answer)],
            IEnumerable items => Of(items),
            _ => [Row(answer)]
        };

    /// <summary>One item as a row (<see cref="Of"/>); a row already made (a dictionary by column name) is kept as it is.</summary>
    public static IReadOnlyDictionary<string, object?> Row(object? item)
    {
        if (item is null or string || item.GetType().IsPrimitive || item is decimal) return new Dictionary<string, object?> { ["value"] = item };
        if (item is IReadOnlyDictionary<string, object?> ready) return ready;
        return item.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0 && Show(p.PropertyType))
            .ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(item), StringComparer.Ordinal);
    }

    /// <summary>
    /// The rows the grid asked for: the quick search keeps a row with a text value that contains it (case ignored); each column filter keeps the rows whose value equals it (<c>eq</c>) or contains it
    /// (any other operator), compared as invariant text with the case ignored. The filters a query took as its arguments are not in <paramref name="call"/> (the provider took them out).
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Narrow(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, NamedQueryCall call)
        => Narrow(rows, call.Search, call.Filters);

    /// <summary>
    /// The rows kept by a quick search and column filters (<see cref="Narrow(IReadOnlyList{IReadOnlyDictionary{string, object?}}, NamedQueryCall)"/>); SCRUM-1320: also the rows a computed grid
    /// with <c>filterRows</c> narrows after the query.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Narrow(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? search, IEnumerable<GridFilter> filters)
    {
        IEnumerable<IReadOnlyDictionary<string, object?>> query = rows;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            query = query.Where(r => r.Values.Any(v => v is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var f in filters)
        {
            var field = f.Field;
            var value = f.Value;
            query = f.Op == "eq"
                ? query.Where(r => string.Equals(TextOf(r, field), value, StringComparison.OrdinalIgnoreCase))
                : query.Where(r => (TextOf(r, field) ?? "").Contains(value ?? "", StringComparison.OrdinalIgnoreCase));
        }
        return query.ToList();
    }

    /// <summary><see cref="Of"/> then <see cref="Narrow"/>, with the count of the rows: the answer of a named query that lists objects.</summary>
    public static (IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total) Answer(IEnumerable? items, NamedQueryCall call)
    {
        var rows = Narrow(Of(items), call);
        return (rows, rows.Count);
    }

    private static string? TextOf(IReadOnlyDictionary<string, object?> row, string field) => row.TryGetValue(field, out var v) ? System.Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    private static bool Show(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t == typeof(string) || t.IsPrimitive || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(TimeSpan) || t.IsEnum;
    }
}
