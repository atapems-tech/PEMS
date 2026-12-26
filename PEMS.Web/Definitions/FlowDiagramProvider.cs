using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1419, <c>flow-diagram</c>: a flow as the inputs of the step diagram, ONE row for <c>bindings.fill</c>: <c>boxes</c> (its statuses), <c>steps</c> (its transitions) and <c>joinUrl</c>, with what is
/// wrong at each. Filter <c>ref</c>. Parameters are the templates of the addresses: <c>boxUrl</c>, <c>stepUrl</c>, <c>addUrl</c> (each with <c>{slug}</c>), <c>joinUrl</c> (with <c>{from}</c> and
/// <c>{to}</c>), and for an empty picture <c>firstUrl</c> (the first status) and <c>missingUrl</c> (the flow itself).
/// </summary>
public sealed class FlowDiagramProvider(IServiceScopeFactory scopes) : StudioProvider(scopes)
{
    public override string Key => "flow-diagram";

    protected override Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<JsonObject>>([Row(view, request.Parameters)]);

    /// <summary>A model without a flow: the picture is empty and offers to make one.</summary>
    protected override IReadOnlyList<JsonObject> Missing(GridDataRequest request)
        => request.Parameters.GetValueOrDefault("missingUrl") is not { Length: > 0 } template ? [] : [new JsonObject
        {
            ["start"] = Start(StudioView.Fill(template, WorkbenchRows.FilterValue(request, "ref"), Uri.EscapeDataString), DefinitionChanges.IsPersian(request.Culture) ? "ساخت گردش‌کار این مدل" : "Make the workflow of this model"),
        }];

    private static JsonObject Start(string url, string label) => new() { ["url"] = url, ["label"] = label, ["icon"] = "bi-plus-lg" };

    public static JsonObject Row(StudioView view, IReadOnlyDictionary<string, string?> addresses)
    {
        var statuses = Items(view, "statuses");
        var first = (statuses.FirstOrDefault(s => DefinitionChecks.On(s.Item["initial"])).Item ?? statuses.FirstOrDefault().Item)?["slug"]?.ToString();
        return new JsonObject
        {
            ["boxes"] = new JsonArray(statuses.Select(s => (JsonNode?)Box(view, s.Item, s.At, first, addresses)).ToArray()),
            ["steps"] = new JsonArray(Items(view, "transitions").Select(t => (JsonNode?)Step(view, t.Item, t.At, addresses)).ToArray()),
            ["joinUrl"] = view.Address(addresses.GetValueOrDefault("joinUrl")),
            ["start"] = view.Address(addresses.GetValueOrDefault("firstUrl")) is { } url ? Start(url, view.Say("Add the first status", "افزودن نخستین وضعیت")) : null,
        };
    }

    private static List<(JsonObject Item, int At)> Items(StudioView view, string list)
        => (view.Current[list] as JsonArray ?? []).Select((item, at) => (Item: item as JsonObject, At: at)).Where(x => KindChecks.Str(x.Item?["slug"]) is not null).Select(x => (x.Item!, x.At)).ToList();

    private static JsonObject Box(StudioView view, JsonObject status, int at, string? first, IReadOnlyDictionary<string, string?> addresses)
    {
        var slug = KindChecks.Str(status["slug"])!;
        var (begins, ends, retired) = (slug == first, DefinitionChecks.On(status["final"]), DefinitionChecks.On(status["retired"]));
        return new JsonObject
        {
            ["key"] = slug, ["label"] = view.TextOf(status["title"]) ?? slug, ["tone"] = FlowPicture.ToneOf(status, begins), ["first"] = begins, ["final"] = ends, ["muted"] = retired,
            ["note"] = retired ? view.Say("no longer used", "دیگر به کار نمی‌رود") : begins ? view.Say("records start here", "رکوردها از اینجا آغاز می‌شوند") : ends ? view.Say("end", "پایان") : null,
            ["url"] = view.Address(addresses.GetValueOrDefault("boxUrl"), ("slug", slug)), ["addUrl"] = retired ? null : view.Address(addresses.GetValueOrDefault("addUrl"), ("slug", slug)),
            ["problem"] = view.ProblemAt("/statuses/" + at),
        };
    }

    private static JsonObject Step(StudioView view, JsonObject step, int at, IReadOnlyDictionary<string, string?> addresses)
    {
        var slug = KindChecks.Str(step["slug"])!;
        var from = step["from"] is JsonArray many ? many.Select(KindChecks.Str).OfType<string>() : new[] { KindChecks.Str(step["from"]) }.OfType<string>();
        return new JsonObject
        {
            ["key"] = slug, ["label"] = view.TextOf(step["title"]) ?? slug, ["from"] = new JsonArray(from.Select(f => (JsonNode?)f).ToArray()), ["to"] = KindChecks.Str(step["to"]) ?? "",
            ["note"] = Note(view, step), ["muted"] = DefinitionChecks.On(step["retired"]), ["url"] = view.Address(addresses.GetValueOrDefault("stepUrl"), ("slug", slug)), ["problem"] = view.ProblemAt("/transitions/" + at),
        };
    }

    /// <summary>Who may take the step, whether it has a condition, and how much follows it.</summary>
    private static string? Note(StudioView view, JsonObject step)
    {
        var parts = new List<string>();
        if ((step["roles"] as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().ToList() is { Count: > 0 } roles) parts.Add(view.Join(roles));
        if (ConditionRows.Read(KindChecks.Str(step["condition"])) is not { Rows.Count: 0 }) parts.Add(view.Say("with its condition", "با شرط"));
        if (step["effects"] is JsonArray { Count: > 0 } effects) parts.Add(view.Say("effects after it", "اثر پس از آن") + ": " + effects.Count);
        return parts.Count == 0 ? null : view.Join(parts);
    }
}
