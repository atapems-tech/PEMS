using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1269: the values a preview shows in place of stored ones, made from the type of a field or column alone: nothing is read, so a field that has no column yet shows like any other. Pure.</summary>
public static class SampleData
{
    public const int Rows = 3;

    private static readonly DateTime Day = new(2026, 3, 21, 9, 30, 0, DateTimeKind.Unspecified);

    /// <summary>The value of a field of <paramref name="type"/> in the sample row <paramref name="row"/> (from 1).</summary>
    public static object Value(string? type, int row, CultureInfo culture) => type switch
    {
        "number" => 10 * row,
        "decimal" => 1250.5m * row,
        "date" => Day.Date.AddDays(row),
        "datetime" => Day.AddDays(row),
        "bool" => row % 2 == 1,
        _ => string.Create(culture, $"{Word.Resolve(culture)} {row}"),
    };

    /// <summary>The same value as a record holds it: a date as ISO text, a yes/no as true or false.</summary>
    public static string Text(string? type, int row, CultureInfo culture) => Value(type, row, culture) switch
    {
        DateTime date => date.ToString("s", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        var text => text.ToString() ?? "",
    };

    /// <summary>The sample rows of a model: every field by its slug, and an id.</summary>
    public static IReadOnlyList<object> Of(JsonObject? model, CultureInfo culture)
        => Enumerable.Range(1, Rows).Select(row =>
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = row };
            foreach (var field in (model?["fields"] as JsonArray ?? []).OfType<JsonObject>())
                if (EntityJson.Str(field["slug"]) is { } slug) values[slug] = Value(EntityJson.Str(field["type"]), row, culture);
            return (object)values;
        }).ToList();

    private static readonly TranslatableText Word = TranslatableText.Of(("en", "Sample"), ("fa", "نمونه"));
}

/// <summary>SCRUM-1269: a source of rows as the preview answers it: sample rows of the model its parameters name, whatever is asked; the real provider is never called.</summary>
internal sealed class SampleRowsProvider(string key, IDefinitionStore store) : IGridDataProvider
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        JsonObject? model = null;
        foreach (var named in request.Parameters.Values.OfType<string>().Where(v => Slug.IsValid(v.Split('.')[0])))
            model ??= await store.GetPublishedAsync(SlugKinds.Model, named, ct: ct) is { } found ? JsonNode.Parse(found.PayloadJson) as JsonObject : null;
        var rows = SampleData.Of(model, CultureInfo.GetCultureInfo(request.Culture));
        return (rows, rows.Count);
    }
}

/// <summary>SCRUM-1269: a source of choices as the preview answers it: a few sample choices; the real provider is never called.</summary>
internal sealed class SampleOptionsProvider(string key) : IDataSourceProvider
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        var culture = CultureInfo.GetCultureInfo(request.Culture);
        return Task.FromResult<IReadOnlyList<FieldOption>>(Enumerable.Range(1, SampleData.Rows)
            .Select(n => new FieldOption { Value = n.ToString(CultureInfo.InvariantCulture), Label = SampleData.Text(null, n, culture) }).ToList());
    }
}

/// <summary>
/// SCRUM-1269: the components of a preview. A preview runs no script, so a list, which reads its rows with one, is drawn as a table of its shown columns with sample rows, and the fields of a
/// record that has no value get a sample one. Every other component is drawn as it is.
/// </summary>
public sealed class SampleComponentRenderer(IPemsComponentRenderer inner) : IPemsComponentRenderer
{
    private static readonly TranslatableText Caption = TranslatableText.Of(("en", "Sample rows"), ("fa", "ردیف‌های نمونه"));

    public Task<string> RenderAsync(string key, IDictionary<string, object?> parameters, CultureInfo? culture = null)
    {
        var language = culture ?? CultureInfo.CurrentUICulture;
        if (parameters.Values.OfType<DataGridOptions>().FirstOrDefault() is { } grid) return inner.RenderAsync("table", Table(grid, language), culture);
        var drawn = parameters.ToDictionary(p => p.Key, p => p.Value is RecordViewOptions record ? Filled(record, language) : p.Value);
        return inner.RenderAsync(key, drawn, culture);
    }

    public Task<string> RenderAsync<TComponent>(IDictionary<string, object?> parameters, CultureInfo? culture = null) where TComponent : Microsoft.AspNetCore.Components.IComponent
        => inner.RenderAsync<TComponent>(parameters, culture);

    private static Dictionary<string, object?> Table(DataGridOptions grid, CultureInfo culture)
    {
        var shown = grid.Columns.Where(c => !c.Hidden).ToList();
        var view = new ViewDescriptor
        {
            Id = grid.Id, Title = Caption,
            Columns = shown.Select(c => new ColumnDescriptor
            {
                Key = c.Key, Header = c.Header, Width = c.Width,
                Alignment = (c.Align ?? (c.Type == "number" ? "end" : "start")) switch { "end" => ColumnAlignment.End, "center" => ColumnAlignment.Center, _ => ColumnAlignment.Start },
                Kind = c.Type switch { "date" => ValueKind.Date, "datetime" => ValueKind.DateTime, _ => ValueKind.Auto },
            }).ToList(),
        };
        var rows = Enumerable.Range(1, SampleData.Rows).Select(row => (IReadOnlyDictionary<string, object?>)shown.ToDictionary(c => c.Key, c => (object?)Cell(c, row, culture))).ToList();
        return new Dictionary<string, object?> { ["View"] = view, ["Rows"] = rows };
    }

    /// <summary>The cell of a column: the names of its actions, one of its labels, else a value of its type.</summary>
    private static object Cell(GridColumn column, int row, CultureInfo culture)
        => column.Actions.Count > 0 ? string.Join(" | ", column.Actions.Select(a => a.Label.Resolve(culture)))
            : column.Labels is { Count: > 0 } labels ? labels.Values.ElementAt((row - 1) % labels.Count).Resolve(culture)
            : SampleData.Value(column.Type, row, culture);

    /// <summary>The record with a sample value for every field that has none.</summary>
    public static RecordViewOptions Filled(RecordViewOptions record, CultureInfo culture)
    {
        var values = new Dictionary<string, string?>(record.Values ?? new Dictionary<string, string?>(), StringComparer.Ordinal);
        foreach (var field in record.Fields.Where(f => string.IsNullOrEmpty(values.GetValueOrDefault(f.Key)))) values[field.Key] = SampleData.Text(field.Type, 1, culture);
        return record with { Values = values };
    }
}
