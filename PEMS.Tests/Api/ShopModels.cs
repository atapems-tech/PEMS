using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Api;

/// <summary>Made-up models behind the model API, with their rows in memory: <c>shop.item</c> has a form, <c>shop.order</c> also a workflow, and <c>shop.stock</c>
/// is only read. The delete of an order asks to confirm the sign-in. The definitions come from the real derivation; only what would touch a database is a stand-in.</summary>
public sealed class ShopModels : IDefinitionStore, IRowVersions
{
    private const string Note = """{ "slug": "note", "type": "text", "title": { "fa": "یادداشت", "en": "Note" } }""";
    private const string Name = """{ "slug": "name", "type": "text", "maxLength": 50, "required": true, "title": { "fa": "نام", "en": "Name" } }""";

    private static readonly IReadOnlyList<PublishedDefinition> Definitions =
    [
        Of(SlugKinds.Model, "shop.item", $$"""{ "titleField": "name", "fields": [ {{Name}}, {{Note}}, { "slug": "price", "type": "decimal", "title": { "fa": "بها", "en": "Price" } } ] }"""),
        Of(SlugKinds.Model, "shop.order", $$"""{ "titleField": "name", "fields": [ {{Name}}, { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }"""),
        Of(SlugKinds.Model, "shop.stock", $$"""{ "titleField": "name", "derived": ["read", "export"], "fields": [ {{Name}} ] }"""),
        Of(SlugKinds.Flow, "shop.order", """
            { "slug": "order", "model": "order",
              "statuses": [ { "slug": "draft", "title": { "fa": "پیش‌نویس", "en": "Draft" }, "initial": true }, { "slug": "sent", "title": { "fa": "فرستاده", "en": "Sent" } },
                            { "slug": "closed", "title": { "fa": "بسته", "en": "Closed" }, "final": true } ],
              "transitions": [ { "slug": "send", "title": { "fa": "فرستادن", "en": "Send" }, "from": ["draft"], "to": "sent" },
                               { "slug": "close", "title": { "fa": "بستن", "en": "Close" }, "from": ["sent"], "to": "closed" } ] }
            """),
        Of("action", "shop.order.delete", """
            { "kind": "handler", "handler": "record.delete", "permission": "shop.order.delete", "parameters": { "model": "shop.order" },
              "stepUp": { "resource": "Shop", "action": "Delete" } }
            """),
    ];

    private static PublishedDefinition Of(string kind, string key, string payload) => new(kind, key, "core", 1, payload, kind + key, """{ "fa": "فروشگاه", "en": "Shop" }""");

    private sealed record Row(int Id, Dictionary<string, object?> Values, long Version);

    private readonly List<(string Model, Row Row)> _rows = [];
    private readonly SemaphoreSlim _one = new(1, 1);
    private long _version;

    /// <summary>The step the role of the user may not take.</summary>
    public string? StepOfOthers { get; set; }

    /// <summary>What the last export was asked.</summary>
    public IReadOnlyDictionary<string, string?>? Exported { get; private set; }

    public int Add(string model, params (string Field, object? Value)[] values)
    {
        lock (_rows)
        {
            var row = new Row(_rows.Count + 1, values.ToDictionary(v => v.Field, v => v.Value), ++_version);
            _rows.Add((model, row));
            return row.Id;
        }
    }

    private Row? Find(string? model, int id) { lock (_rows) return _rows.FirstOrDefault(r => r.Model == model && r.Row.Id == id).Row; }

    public IReadOnlyDictionary<string, object?>? Values(string model, int id) => Find(model, id)?.Values;

    private void Change(string model, int id, Action<Dictionary<string, object?>>? change)
    {
        lock (_rows)
        {
            var at = _rows.FindIndex(r => r.Model == model && r.Row.Id == id);
            if (change is null) { _rows.RemoveAt(at); return; }
            var values = new Dictionary<string, object?>(_rows[at].Row.Values);
            change(values);
            _rows[at] = (model, new Row(id, values, ++_version));
        }
    }

    public static void Register(IServiceCollection services, ShopModels shop) => services
        .AddHttpContextAccessor()
        .AddSingleton<IRowVersions>(shop)
        .AddSingleton<IDefinitionStore>(new DerivedModelStore(shop))
        .AddSingleton<IDefinitionAccess>(sp => new PermissionDefinitionAccess(sp.GetRequiredService<IPermissionService>()))
        .AddScoped<RecordModelRegistry>()
        .AddScoped<HiddenFields>()
        .AddScoped(sp => new DataSourceExecutor(sp.GetRequiredService<IDefinitionStore>(), sp.GetRequiredService<IDefinitionAccess>(), [new Records(shop), new Steps(shop)]))
        .AddScoped(sp => new ActionExecutor(sp.GetRequiredService<IDefinitionStore>(), sp.GetRequiredService<IDefinitionAccess>(),
            [new Handler("record.save", shop.Save), new Handler("record.delete", shop.Delete), new Handler("workflow.transition", shop.Take), new Handler("file.export", shop.Export)], new Confirmation()));

    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(Definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<PublishedDefinition>>(Definitions.Where(d => d.Kind == kind).ToList());

    public Task<byte[]?> OfAsync(string model, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
        => Task.FromResult(Find(model, id) is { } row ? BitConverter.GetBytes(row.Version) : null);

    public async Task<T> HoldAsync<T>(string model, int id, IReadOnlyCollection<string> roles, string? userName, Func<byte[]?, T?> refuse,
        Func<Task<(ActionOutcome Outcome, T Answer)>> write, CancellationToken ct) where T : class
    {
        await _one.WaitAsync(ct);
        try { return refuse(await OfAsync(model, id, roles, userName, ct)) ?? (await write()).Answer; }
        finally { _one.Release(); }
    }

    private static int IdOf(IReadOnlyDictionary<string, string?> values) => int.TryParse(values.GetValueOrDefault("id"), out var id) ? id : 0;

    private ActionOutcome Save(ActionInvocation asked)
    {
        var (model, id, given) = ((string)asked.Parameters!["model"]!, IdOf(asked.Values), asked.Values.Where(v => v.Key != "id").ToList());
        if (asked.Values.TryGetValue("name", out var name) ? name is not { Length: > 0 } : id == 0)
            return ActionOutcome.Refused("name", TranslatableText.Of(("en", "Name is required."), ("fa", "نام لازم است.")));
        if (id == 0) id = Add(model, ("status", model == "shop.order" ? "draft" : null));
        Change(model, id, values => { foreach (var (field, value) in given) values[field] = value; });
        return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture) });
    }

    private ActionOutcome Delete(ActionInvocation asked)
    {
        Change((string)asked.Parameters!["model"]!, IdOf(asked.Values), null);
        return ActionOutcome.Done();
    }

    private ActionOutcome Take(ActionInvocation asked)
    {
        Change("shop.order", IdOf(asked.Values), values => values["status"] = asked.Values["transition"] == "send" ? "sent" : "closed");
        return ActionOutcome.Done();
    }

    private ActionOutcome Export(ActionInvocation asked)
    {
        Exported = asked.Values;
        return ActionOutcome.Download(new FileResult(new MemoryStream([1]), "rows.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
    }

    private sealed class Handler(string key, Func<ActionInvocation, ActionOutcome> run) : IActionHandler
    {
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(run(invocation));
    }

    private sealed class Confirmation : IStepUpVerifier
    {
        public Task<StepUpResult> VerifyAsync(StepUpRequest request, CancellationToken ct)
            => Task.FromResult(request.AssertionJson is null ? new StepUpResult(StepUpStatus.Challenge, """{"challenge":"made-up"}""") : new StepUpResult(StepUpStatus.Passed));
    }

    private sealed class Records(ShopModels shop) : IGridDataProvider
    {
        public string Key => RecordGridProvider.ProviderKey;
        public IReadOnlyCollection<string>? AllowedRoles => null;

        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            List<Row> rows;
            lock (shop._rows) rows = shop._rows.Where(r => r.Model == request.Parameters["model"]).Select(r => r.Row).ToList();
            foreach (var filter in request.Grid.Filters.Where(f => f.Field == "id"))
            {
                var id = int.Parse(filter.Value, CultureInfo.InvariantCulture);
                rows = rows.Where(r => filter.Op switch { "gt" => r.Id > id, "lt" => r.Id < id, _ => r.Id == id }).ToList();
            }
            if (request.Grid.Sort.Any(s => s is { Field: "id", Descending: true })) rows.Reverse();
            var page = rows.Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
                .Select(r => (object)new Dictionary<string, object?>(r.Values) { ["id"] = r.Id }).ToList();
            return Task.FromResult<(IReadOnlyList<object>, int)>((page, rows.Count));
        }
    }

    private sealed class Steps(ShopModels shop) : IGridDataProvider
    {
        public string Key => "model-workflow";
        public IReadOnlyCollection<string>? AllowedRoles => null;

        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            var id = int.Parse(request.Grid.Filters.Single(f => f.Field == "id").Value, CultureInfo.InvariantCulture);
            var step = (shop.Values("shop.order", id)?["status"] as string) switch { "draft" => "send", "sent" => "close", _ => null };
            IReadOnlyList<object> open = step is null ? [] : [new Dictionary<string, object?> { ["actionType"] = step, ["allowed"] = step != shop.StepOfOthers, ["byRule"] = false }];
            return Task.FromResult((open, open.Count));
        }
    }
}
