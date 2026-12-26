using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1419, <c>definition-state</c>: how a definition stands, ONE row in the words of the state bar (<c>bindings.fill</c>): <c>title</c>, <c>marks</c> (published or not, how many changes the draft
/// holds, how many problems) and <c>notice</c>. Filters: <c>ref</c>, and <c>done</c> = <c>published</c> after a publish, which gives the notice with the page its users see. Parameters:
/// <c>problemsUrl</c>, <c>olderUrl</c> (templates with <c>{ref}</c>, <c>{module}</c>, <c>{model}</c>) and <c>page</c> (the reference of the model whose page the users see).
/// </summary>
public sealed class DefinitionStateProvider(IServiceScopeFactory scopes) : StudioProvider(scopes)
{
    public override string Key => "definition-state";

    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct)
    {
        var row = new JsonObject { ["title"] = view.TextOf(DefinitionEditorPayload.Parse(view.Served.Row.TitleJson)) ?? view.Served.Row.Key, ["marks"] = Marks(view, request) };
        if (view.Older)
            row["notice"] = Notice(view.Say("This model is written in the older form. You can read it here and change it in the general editor.", "این مدل به شکل قدیمی نوشته شده است. اینجا آن را می‌بینید و در ویرایشگر عمومی تغییرش می‌دهید."),
                "info", view.Fill(request.Parameters.GetValueOrDefault("olderUrl") ?? "", Uri.EscapeDataString), view.Say("Open the general editor", "باز کردن ویرایشگر عمومی"));
        else if (WorkbenchRows.FilterValue(request, "done") == "published")
            row["notice"] = Notice(view.Say("Published. The users see it from now on.", "منتشر شد. کاربران از این پس همین را می‌بینند."), "success",
                await PageAsync(services, view, request.Parameters.GetValueOrDefault("page"), ct), view.Say("Open the page of the users", "باز کردن صفحه‌ی کاربران"));
        return [row];
    }

    private static JsonArray Marks(StudioView view, GridDataRequest request)
    {
        var marks = new JsonArray();
        marks.Add(view.Served.Row.PublishedVersion is null ? StudioView.Mark(view.Say("Not published yet", "هنوز منتشر نشده"), "neutral") : StudioView.Mark(view.Say("Published", "منتشرشده"), "success"));
        if (view.Changes.Count is > 0 and var changes)
            marks.Add(StudioView.Mark(view.Say(changes == 1 ? "Draft: 1 change" : $"Draft: {changes} changes", $"پیش‌نویس: {changes} تغییر"), "warning"));
        if (view.Problems > 0)
            marks.Add(StudioView.Mark(view.Say(view.Problems == 1 ? "1 problem" : $"{view.Problems} problems", $"{view.Problems} اشکال"), "danger", view.Fill(request.Parameters.GetValueOrDefault("problemsUrl") ?? "", Uri.EscapeDataString)));
        return marks;
    }

    private static JsonObject Notice(string text, string tone, string? url, string label)
    {
        var notice = new JsonObject { ["text"] = text, ["tone"] = tone };
        if (url is { Length: > 0 }) (notice["url"], notice["urlLabel"]) = (url, label);
        return notice;
    }

    /// <summary>The page on which the users see the records of a model: the one its list names, its first list, or the page every model has.</summary>
    private static async Task<string?> PageAsync(IServiceProvider services, StudioView view, string? template, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(template)) return null;
        var reference = view.Fill(template, text => text);
        var (_, payload) = await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), reference, ct);
        return payload?.Root is { } model ? PageOf(model, view.Served.Row.Key) : null;
    }

    public static string PageOf(JsonObject model, string key)
        => model["list"] is JsonObject lists ? KindChecks.Str(lists["page"]) ?? "/p/" + (lists.FirstOrDefault(l => l.Value is JsonObject).Key ?? key) : "/p/" + key;
}
