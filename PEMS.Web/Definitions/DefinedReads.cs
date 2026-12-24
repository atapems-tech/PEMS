using System.Globalization;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2c): the way code outside the engine reads a data source definition and runs an action definition as the signed-in user, so no module keeps a service of its own for
/// what a definition already says (a count of the sidebar, the rows of a parent record, a new row made from another). The rights, row access and refusals are those of the
/// definition (<see cref="DataSourceExecutor"/>, <see cref="ActionExecutor"/>); a source the user may not read gives no row.
/// </summary>
public interface IDefinedReads
{
    /// <summary>The rows of the grid data source <paramref name="key"/> (first page, up to <paramref name="take"/>), asked with <paramref name="query"/> (<c>f.name</c> parameters).</summary>
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(string key, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default);

    /// <summary>The rows of the data source <paramref name="key"/> bound to <typeparamref name="T"/> by the names of its constructor's parameters (case ignored); a missing or empty column gives the default.</summary>
    Task<List<T>> RowsAsync<T>(string key, object? filters = null, int take = 200, CancellationToken ct = default);

    /// <summary>SCRUM-1090: as the first <c>RowsAsync</c>, for the data source a module ships for <paramref name="role"/> (<c>settings.roles</c>): the code names the role, the module names the source.</summary>
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsOfRoleAsync(string role, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>The first row's <c>count</c> column of the data source <paramref name="key"/> (an aggregate source); 0 when there is no row.</summary>
    Task<int> CountAsync(string key, CancellationToken ct = default);

    /// <summary>Runs the action <paramref name="key"/> with <paramref name="values"/>; the refusal text (in the user's language) when it did not run, else null.</summary>
    Task<string?> RunAsync(string key, object values, CancellationToken ct = default);

    /// <summary>
    /// As <see cref="RunAsync"/>, for the action a module ships for <paramref name="role"/> (<c>settings.roles</c> of the module definitions), and with what the action returned (<c>item.id</c> of its steps): the
    /// code names the role, the module names the action. The refusal text when it did not run, else null with the returned values.
    /// </summary>
    Task<(string? Refusal, IReadOnlyDictionary<string, string?> Returned)> RunRoleAsync(string role, object values, CancellationToken ct = default) => throw new NotSupportedException();

    /// <summary>Whether a module ships an action (or source, or record type) for <paramref name="role"/>.</summary>
    Task<bool> HasRoleAsync(string role, CancellationToken ct = default) => Task.FromResult(false);
}

public sealed class DefinedReads(DataSourceExecutor sources, ActionExecutor actions, ICurrentUserService user, PEMS.Application.Definitions.IDefinitionStore store) : IDefinedReads, PEMS.Application.Interfaces.IDefinedCounts
{
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(string key, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default)
    {
        var asked = (query ?? []).Append(new("pageSize", take.ToString(CultureInfo.InvariantCulture)));
        var result = await sources.QueryAsync(key, asked, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, user.Roles, user.UserName, "core", ct);
        return result.Status != DataStatus.Ok ? [] : (result.Items ?? []).Select(i => i is IReadOnlyDictionary<string, object?> d ? d : new Dictionary<string, object?>()).ToList();
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsOfRoleAsync(string role, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default)
        => await RowsAsync(await PEMS.Application.Definitions.ModuleSettings.RoleAsync(store, role, ct), query, take, ct);

    /// <summary>The properties of <paramref name="values"/> (an anonymous object) as name and text; a date as yyyy-MM-dd, a null as null.</summary>
    private static List<KeyValuePair<string, string?>> Pairs(object? values, string prefix = "")
        => values?.GetType().GetProperties().Select(p => new KeyValuePair<string, string?>(prefix + p.Name, p.GetValue(values) switch { null => null, DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), var v => Convert.ToString(v, CultureInfo.InvariantCulture) })).ToList() ?? [];

    public async Task<List<T>> RowsAsync<T>(string key, object? filters = null, int take = 200, CancellationToken ct = default)
    {
        var constructor = typeof(T).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        return (await RowsAsync(key, Pairs(filters, "f."), take, ct)).Select(row => (T)constructor.Invoke(constructor.GetParameters().Select(p => Bind(row, p)).ToArray())).ToList();
    }

    private static object? Bind(IReadOnlyDictionary<string, object?> row, System.Reflection.ParameterInfo parameter)
    {
        var value = row.FirstOrDefault(c => string.Equals(c.Key, parameter.Name, StringComparison.OrdinalIgnoreCase)).Value;
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (value is null) return type == typeof(string) ? "" : type.IsValueType && Nullable.GetUnderlyingType(parameter.ParameterType) is null ? Activator.CreateInstance(type) : null;
        if (type == typeof(DateTime)) return DateTime.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    public async Task<int> CountAsync(string key, CancellationToken ct = default)
        => Convert.ToInt32((await RowsAsync(key, null, 1, ct)).FirstOrDefault()?.GetValueOrDefault("count") ?? 0, CultureInfo.InvariantCulture);

    public async Task<int> CountFilteredAsync(string key, object? filters, CancellationToken ct = default)
        => Convert.ToInt32((await RowsAsync(key, Pairs(filters, "f."), 1, ct)).FirstOrDefault()?.GetValueOrDefault("count") ?? 0, CultureInfo.InvariantCulture);

    public async Task<int> CountRoleAsync(string role, object? filters, CancellationToken ct = default)
        => await CountFilteredAsync(await PEMS.Application.Definitions.ModuleSettings.RoleAsync(store, role, ct), filters, ct);

    public Task<bool> HasRoleAsync(string role, CancellationToken ct = default) => PEMS.Application.Definitions.ModuleSettings.HasRoleAsync(store, role, ct);

    public async Task<string?> RunAsync(string key, object values, CancellationToken ct = default) => (await RunWithAsync(key, values, ct)).Refusal;

    public async Task<(string? Refusal, IReadOnlyDictionary<string, string?> Returned)> RunRoleAsync(string role, object values, CancellationToken ct = default)
        => await RunWithAsync(await PEMS.Application.Definitions.ModuleSettings.RoleAsync(store, role, ct), values, ct);

    private async Task<(string? Refusal, IReadOnlyDictionary<string, string?> Returned)> RunWithAsync(string key, object values, CancellationToken ct)
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var result = await actions.RunAsync(key, new ActionInvocation(Pairs(values).ToDictionary(v => v.Key, v => v.Value), language, user.Roles, user.UserName), "core", ct);
        if (result.Status == ActionStatus.Ok) return (null, result.Outcome?.Returned ?? new Dictionary<string, string?>());
        var text = result.Outcome?.FormError ?? result.Outcome?.FieldErrors?.Values.FirstOrDefault();
        return (text?.Resolve(CultureInfo.GetCultureInfo(language)) ?? result.Status.ToString(), new Dictionary<string, string?>());
    }
}
