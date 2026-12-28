using System.Globalization;
using System.Text.Json;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Controllers;

/// <summary>What the fields of a form hold when it opens: the saved record, then what the address gives, then the default of a field nothing filled. All
/// reads have the rights of the user.</summary>
internal sealed class FormStartValues(HttpContext http, FormDefinition form, FormRequestContext context, ActionExecutor actions,
    FormLoader? records, OperationReader? reader)
{
    private readonly Dictionary<string, string?> _values = form.Fields.Where(f => !string.IsNullOrEmpty(f.Name))
        .ToDictionary(f => f.Name, _ => (string?)null, StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string?> Values => _values;

    /// <summary>Fills the values for the record <paramref name="id"/>, or for a new one without it. Anything but Ok: the form is not shown.</summary>
    public async Task<DataStatus> FillAsync(string? id, CancellationToken ct)
    {
        var status = await SavedAsync(id, ct);
        if (status != DataStatus.Ok) return status;
        await FromAddressAsync(ct);
        foreach (var f in form.Fields)
            if (!string.IsNullOrEmpty(f.Default) && _values.TryGetValue(f.Name, out var current) && string.IsNullOrEmpty(current)) _values[f.Name] = f.Default;
        return DataStatus.Ok;
    }

    private async Task<DataStatus> SavedAsync(string? id, CancellationToken ct)
    {
        // a form with its own load does not read the record its action writes
        if (form.Load is not { } load) return http.Request.RouteValues["id"]?.ToString() is { } record ? await FromRecordAsync(record, ct) : DataStatus.Ok;
        var given = http.Request.Query.Values();
        if (id is not null) given["id"] = id;
        try
        {
            if (load.Source is { } source) return await FromSourceAsync(source, load.Args, given, ct);
            return reader is null ? DataStatus.Ok : await FromOperationAsync(reader, load, given, id is not null, ct);
        }
        catch (UnauthorizedAccessException) { return DataStatus.Forbidden; }
    }

    private async Task<DataStatus> FromRecordAsync(string id, CancellationToken ct)
    {
        // a form that makes a new record beside the one of the address (the visual of an article) has nothing to read
        if (http.Request.Query[FormModes.Parameter] == FormModes.Create) return DataStatus.Ok;
        if (form.ActionKey is null || records is null) return DataStatus.NotFound;
        var action = await actions.ParametersAsync(form.ActionKey, "core", ct);
        if (!FormLoader.NamesRecord(action)) return DataStatus.Ok;
        if (await records.LoadAsync(action, id, context.Roles, ct) is not { } saved) return DataStatus.NotFound;
        foreach (var (name, value) in saved) if (_values.ContainsKey(name)) _values[name] = value;
        return DataStatus.Ok;
    }

    /// <summary>The first row of a grid data source (with its permission and the user's row rights) fills the fields of the same name.</summary>
    private async Task<DataStatus> FromSourceAsync(string source, IReadOnlyDictionary<string, string>? args, Dictionary<string, string?> given,
        CancellationToken ct)
    {
        var result = await FormSourceLoad.ReadAsync(http.RequestServices, source, args, given, context.Culture, context.Roles, context.UserName, ct);
        if (result.Status == DataStatus.Forbidden) return DataStatus.Forbidden;
        if (result.Status != DataStatus.Ok) return DataStatus.NotFound;
        if (FormSourceLoad.FirstRow(result) is { } first) { Take(first); return DataStatus.Ok; }
        // an address that names a record the load reads (?replyTo=7) and finds no row is not found, never an empty form
        bool Named(string arg) => arg.StartsWith("param:", StringComparison.Ordinal)
            && !string.IsNullOrEmpty(given.GetValueOrDefault(arg["param:".Length..].TrimEnd('?')));
        return given.GetValueOrDefault("id") is not null || args?.Values.Any(Named) == true ? DataStatus.NotFound : DataStatus.Ok;
    }

    /// <summary>The first row of a read operation fills the fields of the same name.</summary>
    private async Task<DataStatus> FromOperationAsync(OperationReader operations, FormLoad load, Dictionary<string, string?> given,
        bool named, CancellationToken ct)
    {
        var parameters = new Dictionary<string, string?>
        {
            ["model"] = load.Model, ["action"] = load.Action, ["args"] = JsonSerializer.Serialize(load.Args
                ?? new Dictionary<string, string> { ["id"] = "param:id" })
        };
        if (await operations.ReadAsync(parameters, context.Culture, context.Roles, context.UserName, ct, given) is not { } rows) return DataStatus.Forbidden;
        if (rows.Count == 0) return named ? DataStatus.NotFound : DataStatus.Ok;   // without an id the form is a new one
        Take(rows[0]);
        return DataStatus.Ok;
    }

    private void Take(IEnumerable<KeyValuePair<string, object?>> row)
    {
        foreach (var (name, value) in row)
            if (_values.ContainsKey(name)) _values[name] = Shown(value, form.Fields.First(f => f.Name == name).Kind);
    }

    /// <summary>A link may fill a field in advance, also by the name the field had before its model was converted.</summary>
    private async Task FromAddressAsync(CancellationToken ct)
    {
        var query = http.Request.Query;
        foreach (var (name, value) in query) if (_values.ContainsKey(name)) _values[name] = value.ToString();
        if (records is null || form.ActionKey is not { } action || query.All(q => _values.ContainsKey(q.Key))) return;
        foreach (var (name, old) in await records.OldNamesAsync(await actions.ParametersAsync(action, "core", ct), ct))
            if (_values.ContainsKey(name) && !query.ContainsKey(name) && query.TryGetValue(old, out var given)) _values[name] = given.ToString();
    }

    /// <summary>A loaded value as the text of a field: a date field takes the date only; a text field keeps the time of a date and time.</summary>
    private static string? Shown(object? value, FieldKind kind) => value switch
    {
        null => null,
        DateTime d when kind == FieldKind.Date || d.TimeOfDay == TimeSpan.Zero => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => EntityJson.Show(value)
    };
}
