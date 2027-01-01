using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Api;

/// <summary>What the API of a model reads and runs for the user of the request: the grid source and the actions its screens use, so the rights, the row
/// access, the rules, the approvals and the history are theirs.</summary>
public sealed class ModelApi(IServiceProvider services, DataSourceExecutor data, ActionExecutor actions, IDefinitionStore store, RecordModelRegistry models,
    HiddenFields hidden, ICurrentUserService currentUser, IHttpContextAccessor accessor)
{
    /// <summary>The address each part of the API runs, with <c>{model}</c> for the key of the model.</summary>
    public const string Rows = "/d/{model}", Export = "/a/{model}.export", Save = "/a/{model}.save", Delete = "/a/{model}.delete",
        Step = "/a/{model}." + ModelDefaults.TransitionSuffix;
    private const string Steps = "/d/{model}." + ModelDefaults.WorkflowSuffix;

    /// <summary>The actions of a row a caller sees in <see cref="AllowedActions"/> beside the steps of its workflow.</summary>
    public const string Edit = "edit", Remove = "delete", AllowedActions = "allowedActions";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public IReadOnlyCollection<string> Roles { get; } = accessor.HttpContext!.User.Roles();
    public string? UserName => currentUser.UserName;
    public static string Culture => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static string Runs(string address, string key) => address.Replace("{model}", key, StringComparison.Ordinal);

    private static string KeyRun(string address, string key) => Runs(address, key)[3..];

    /// <summary>The key of the model an address names; null when it can name none.</summary>
    public static string? KeyOf(string? module, string? model)
        => Slug.IsValid(module) && !Slug.IsReserved(SlugKinds.Module, module!) && Slug.IsValid(model) && !Slug.IsReserved(SlugKinds.Model, model!)
            ? Slug.Address(module!, model!) : null;

    /// <summary>Whether the user may ask <paramref name="address"/> of the model. What does not exist is open here: the controller answers that it is not
    /// found.</summary>
    public async Task<bool> MayAsync(string address, string key, string? id, CancellationToken ct)
    {
        var run = KeyRun(address, key);
        if (address == Rows) return await data.AccessAsync(run, Culture, Roles, UserName, ct: ct) != DataStatus.Forbidden;
        var access = await actions.AccessAsync(run, Invocation(new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id }), ct: ct);
        if (access != ActionAccess.Allowed) return access == ActionAccess.NotFound;
        // one save adds and changes rows, each with its own right
        return address != Save || !await IsRecordSaveAsync(run, ct) || await models.GetAsync(key, ct) is not { } type
            || await RecordAccess.CanWriteAsync(services, type, id is null ? type.CreatePermission : type.EditPermission, Roles, ct);
    }

    private async Task<bool> IsRecordSaveAsync(string run, CancellationToken ct) => Str((await actions.ResolveAsync(run, ct: ct))?["handler"]) == "record.save";

    /// <summary>The names a list of the model knows for this user; null when the model gives its rows to nobody here.</summary>
    public async Task<ApiListNames?> NamesAsync(string key, CancellationToken ct)
    {
        if (await store.GetPublishedAsync("data-source", KeyRun(Rows, key), ct: ct) is not { } source
            || JsonNode.Parse(source.PayloadJson) is not JsonObject root) return null;
        if (Str(root["provider"]) != RecordGridProvider.ProviderKey || root["parameters"] is not JsonObject read) return new(null, null, null);
        var names = EntityJson.Names(read["fields"]).Append("id").Concat((read[RecordGridProvider.AliasParameter] as JsonObject ?? []).Select(a => a.Key))
            .Concat(RecordWholeList.Added(DataSourceExecutor.ParametersOf(read))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        names.ExceptWith(await hidden.OfAsync(source.Key, Roles, ct));
        // a tree has an order of its own, so its rows do not go by their id
        return new(names, names, names.Concat(GridSource.ParamsIn(source.PayloadJson)).ToHashSet(StringComparer.OrdinalIgnoreCase), ByCursor: read["tree"] is null);
    }

    /// <summary>The list query as the grid source reads it. A filter without an operator asks for the value itself.</summary>
    public static Dictionary<string, string?> Grid(ApiListQuery asked)
    {
        var query = asked.Filters.ToDictionary(f => "f." + f.Key,
            f => (string?)(f.Value.IndexOf(':') is > 0 and var at && GridRequest.IsOperator(f.Value[..at]) ? f.Value : "eq:" + f.Value), StringComparer.Ordinal);
        query["page"] = asked.Page.ToString(CultureInfo.InvariantCulture);
        query["pageSize"] = asked.PageSize.ToString(CultureInfo.InvariantCulture);
        if (asked.Sort.Count > 0) query["sort"] = string.Join(',', asked.Sort.Select(s => (s.Descending ? "-" : "") + s.Field));
        if (asked.Q is { } text) query["q"] = text;
        if (asked.AfterId is { } last) query["f.id"] = (asked.Sort[0].Descending ? "lt:" : "gt:") + last.ToString(CultureInfo.InvariantCulture);
        return query;
    }

    public Task<DataResult> QueryAsync(string key, IEnumerable<KeyValuePair<string, string?>> query, CancellationToken ct) => ReadAsync(Rows, key, query, ct);

    private Task<DataResult> ReadAsync(string address, string key, IEnumerable<KeyValuePair<string, string?>> query, CancellationToken ct)
        => data.QueryAsync(KeyRun(address, key), query, Culture, Roles, UserName, "core", ct);

    private static KeyValuePair<string, string?> OfRow(int id) => new("f.id", "eq:" + id.ToString(CultureInfo.InvariantCulture));

    /// <summary>One row with the actions the user may take on it; null when there is none the user may see.</summary>
    public async Task<JsonObject?> RowAsync(string key, int id, CancellationToken ct)
    {
        var read = await QueryAsync(key, [OfRow(id), new("pageSize", "1")], ct);
        if (read.Items is not { Count: > 0 } items || JsonSerializer.SerializeToNode(items[0], Web) is not JsonObject row) return null;
        row[AllowedActions] = new JsonArray((await AllowedAsync(key, id, ct)).Select(a => (JsonNode?)a).ToArray());
        return row;
    }

    private async Task<IReadOnlyList<string>> AllowedAsync(string key, int id, CancellationToken ct)
    {
        var (allowed, row) = (new List<string>(), id.ToString(CultureInfo.InvariantCulture));
        if (await SaveAsync(key, create: false, ct) is not null && await MayAsync(Save, key, row, ct)) allowed.Add(Edit);
        if (await ExistsAsync(Delete, key, ct) && await MayAsync(Delete, key, row, ct)) allowed.Add(Remove);
        if (await ExistsAsync(Step, key, ct)) allowed.AddRange((await StepsAsync(key, id, ct)).Where(s => s.Allowed).Select(s => s.Slug));
        return allowed;
    }

    public async Task<bool> ExistsAsync(string address, string key, CancellationToken ct) => await actions.ResolveAsync(KeyRun(address, key), ct: ct) is not null;

    /// <summary>What the save of the model takes for a new row or for a change: the posted name of each field it writes. Null when the model offers it not;
    /// without a map when the save is an action of its own.</summary>
    public async Task<ModelSave?> SaveAsync(string key, bool create, CancellationToken ct)
    {
        if (await actions.ResolveAsync(KeyRun(Save, key), ct: ct) is not { } action) return null;
        var parameters = action["parameters"] as JsonObject;
        var own = parameters?[create ? "create" : "update"];
        if (Off(own)) return null;
        var map = (own as JsonObject)?["map"] as JsonObject ?? parameters?["map"] as JsonObject;
        return new(map?.Where(m => Str(m.Value) is not null).ToDictionary(m => m.Key, m => Str(m.Value)!, StringComparer.Ordinal), await models.GetAsync(key, ct));
    }

    /// <summary>The steps of the workflow of the model.</summary>
    public async Task<IReadOnlyList<string>> StepNamesAsync(string key, CancellationToken ct)
        => await models.GetAsync(key, ct) is { } type && await ModelFlows.ForAsync(services, type, ct) is { } flow
            ? flow.Transitions.Where(t => !t.Retired).Select(t => t.Slug).ToList() : [];

    /// <summary>A step that can leave the present status of a row; <paramref name="ByRule"/>: a rule closes it, not the role of the user.</summary>
    private readonly record struct OpenStep(string Slug, bool Allowed, bool ByRule);

    private async Task<IReadOnlyList<OpenStep>> StepsAsync(string key, int id, CancellationToken ct)
        => ((await ReadAsync(Steps, key, [OfRow(id), new("f.part", "eq:actions")], ct)).Items ?? []).OfType<IReadOnlyDictionary<string, object?>>()
            .Where(s => s.GetValueOrDefault("actionType") is string)
            .Select(s => new OpenStep((string)s["actionType"]!, s.GetValueOrDefault("allowed") is true, s.GetValueOrDefault("byRule") is true)).ToList();

    /// <summary>Why the row cannot take the step now; null when its rules decide.</summary>
    public async Task<StepRefusal?> StepRefusalAsync(string key, int id, string step, CancellationToken ct)
    {
        if (!(await StepNamesAsync(key, ct)).Contains(step)) return StepRefusal.Unknown;
        var open = (await StepsAsync(key, id, ct)).Where(s => s.Slug == step).ToList();
        return open.Count == 0 ? StepRefusal.OtherStatus : open[0] is { Allowed: false, ByRule: false } ? StepRefusal.NotAllowed : null;
    }

    public Task<ActionResult> RunAsync(string address, string key, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
        => actions.RunAsync(KeyRun(address, key), Invocation(values), "core", ct);

    private ActionInvocation Invocation(IReadOnlyDictionary<string, string?> values)
        => new(values, Culture, Roles, UserName, null, accessor.HttpContext!.Connection.RemoteIpAddress?.ToString(),
            accessor.HttpContext.Request.Headers.UserAgent.ToString());
}

/// <summary>Why a step is not taken: the workflow has no such step, the row is in another status, or the role is missing.</summary>
public enum StepRefusal { Unknown, OtherStatus, NotAllowed }
