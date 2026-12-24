using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1384: "searched": true on a select or multiSelect field with optionsFrom (or optionsSource): the page holds no list. The choices come from the same source, under the same rights, a page at
// a time and by the words the user types (GET /f/{form}/options/{field}?q=&page=); the form itself reads the options of the chosen values only, which label them and check the post. So a list has no
// number where it stops:
//   { "name": "vendorId", "kind": "select", "optionsFrom": "vendor-options", "searched": true }
/// <summary>One page of the options whose label holds every word of <paramref name="Text"/>, or the options of <paramref name="Values"/>.</summary>
public sealed record OptionSearch(string? Text, int Page = 1, IReadOnlyCollection<string>? Values = null)
{
    /// <summary>The request value that says only one searched field is asked: the form reads no list.</summary>
    public const string OneField = "$options";
    public const int PageSize = 20, MaxPage = 1000, MaxWords = 8;

    public int Skip => Values is null ? (Page - 1) * PageSize : 0;

    /// <summary>How many options a source reads: up to the end of the page and one more, which says that others follow.</summary>
    public int Rows => Values?.Count ?? (Skip + PageSize + 1);

    private IEnumerable<string> Words => (Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxWords);

    /// <summary>Whether the database can search the options of these source parameters: fixed first options, options taken out after the read and a composed value are searched in the list as read.</summary>
    public static bool InDatabase(IReadOnlyDictionary<string, string?> parameters)
        => !new[] { "first", "exclude", "keepCurrent" }.Any(parameters.ContainsKey) && !EntityLabel.IsTemplate(parameters.GetValueOrDefault("value"));

    /// <summary>The search over a list that was read whole.</summary>
    public IReadOnlyList<FieldOption> Of(IReadOnlyList<FieldOption> all)
        => all.Where(o => Values?.Contains(o.Value) ?? Words.All(w => o.Label.Resolve(CultureInfo.CurrentUICulture).Contains(w, StringComparison.CurrentCultureIgnoreCase))).Skip(Skip).Take(Rows - Skip).ToList();

    /// <summary>The search as conditions on the rows of a model: every word in one of the <paramref name="label"/> columns, or the value one of the asked. Returns the rows to read.</summary>
    public int Narrow(RecordFilter filter, RecordType type, string value, IReadOnlyList<string> label)
    {
        if (Values is not null)
        {
            var field = RecordFields.Of(type, value)!;
            var asked = Values.Select(v => field.IsText ? v : RecordValues.Convert(field, v, null)).Where(v => v is not (null or EntityJson.NotConvertible)).ToList();
            if (asked.Count == 0) filter.Add("1 = 0");
            else filter.Among(RecordSql.Column(type, value), asked);
            return Rows;
        }
        foreach (var word in Words)
        {
            var like = filter.Param(RecordSql.Like(word, true, true));
            filter.Add(label.Count == 0 ? "1 = 0" : "(" + string.Join(" OR ", label.Select(c => $"CAST({c} AS nvarchar(4000)) LIKE {like} ESCAPE '\\'")) + ")");
        }
        return Rows;
    }

    /// <summary>The same over the rows of an entity; <paramref name="shown"/> are the related properties the label reads.</summary>
    public IQueryable<T> Narrow<T>(IQueryable<T> query, string value, string label, IReadOnlyDictionary<string, (PropertyInfo Navigation, PropertyInfo Property)> shown)
    {
        var x = Expression.Parameter(typeof(T), "x");
        Expression One(IEnumerable<Expression> any) => any.Aggregate((Expression)Expression.Constant(false), Expression.OrElse);
        IQueryable<T> Where(Expression condition) => query.Where(Expression.Lambda<Func<T, bool>>(condition, x));
        if (Values is not null)
        {
            var property = Expression.Property(x, value);
            return Where(One(Values.Select(v => EntityJson.Convert(property.Type, v)).Where(v => v is not (null or EntityJson.NotConvertible)).Select(v => Expression.Equal(property, Expression.Constant(v, property.Type)))));
        }
        var read = EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)).Select(f => Expression.Property(x, f))
            .Concat(shown.Values.Select(s => Expression.Property(Expression.Property(x, s.Navigation), s.Property))).Where(p => p.Type == typeof(string)).ToList();
        foreach (var word in Words) query = Where(One(read.Select(p => Expression.Call(p, nameof(string.Contains), null, Expression.Field(Expression.Constant(new StrongBox<string>(word)), "Value")))));
        return query;
    }
}
