using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-state</c>: how a definition stands, ONE row in the words of the state bar (<c>bindings.fill</c>): <c>trail</c> (the way to it),
/// <c>title</c>, <c>marks</c> (published or not, how many changes and problems the draft holds, a model with its workflows), <c>settled</c>
/// (nothing to publish), <c>openTab</c> (of <c>f.part</c>, or of the place <c>f.at</c>) and <c>notice</c>; a product update that the own copy does not have yet is a mark too.</summary>
public sealed class DefinitionStateProvider(IServiceScopeFactory scopes) : StudioProvider(scopes, "definition-state")
{
    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request,
        CancellationToken ct)
    {
        var module = await ModuleAsync(services, view, ct);
        var definitions = services.GetRequiredService<IDefinitionService>();
        var changes = (await DefinitionDesigner.ChangesAsync(definitions, view.Served, view.Culture, ct)).Count;
        var marks = Marks(view, module, request, changes);
        if ((await DefinitionDesigner.ProductLinesAsync(definitions, view.Served, view.Culture, ct)).Count(line => line.Updated) is > 0 and var updated)
            marks.Add(StudioView.Mark(view.Say(EngineText("studio.productUpdate", updated)), "info",
                view.Fill(request.Parameters.GetValueOrDefault("productUrl") ?? "", Uri.EscapeDataString)));
        var row = new JsonObject
        {
            ["trail"] = Trail(view, module, request), ["title"] = TitleOf(view, view.Served.Row),
            ["openTab"] = OpenTab(view, WorkbenchRows.FilterValue(request, "part"), WorkbenchRows.FilterValue(request, "at")),
            ["marks"] = marks, ["settled"] = changes == 0 && view.Served.Row.PublishedVersion is not null,
        };
        if (view.Older)
            row["notice"] = Notice(view.Say(EngineText("definition.modelWrittenOlderFormYou")),
                "info", view.Fill(request.Parameters.GetValueOrDefault("olderUrl") ?? "", Uri.EscapeDataString),
                    view.Say(EngineText("definition.openGeneralEditor")));
        else if (WorkbenchRows.FilterValue(request, "done") == "published")
            row["notice"] = Notice(view.Say(EngineText("definition.publishedUsersSeeFromNow")), "success",
                await PageAsync(services, view, request.Parameters.GetValueOrDefault("page"), ct),
                    view.Say(EngineText("definition.openPageUsers2")));
        return [row];
    }

    // inside a part of the definition the tab the part belongs to stays marked
    private static string? OpenTab(StudioView view, string tab, string at)
        => JsonPointer.Segments(at) is [var section, ..] ? DefinitionCatalog.TabOf(view.Served.Row.Kind, section) ?? tab : tab;

    private static string TitleOf(StudioView view, DefinitionSummary row) => view.TextOf(DefinitionEditorPayload.Parse(row.TitleJson)) ?? row.Key;

    /// <summary>The module of a model; null for any other definition.</summary>
    private static async Task<DefinitionSummary?> ModuleAsync(IServiceProvider services, StudioView view, CancellationToken ct)
        => view.Served.Row.Kind != SlugKinds.Model ? null : await services.GetRequiredService<IDefinitionService>()
            .FindAsync(view.Served.Row.AppKey, SlugKinds.Module, view.Served.Row.Key.Split('.')[0], ct);

    private static JsonArray Trail(StudioView view, DefinitionSummary? module, GridDataRequest request)
    {
        var trail = new JsonArray();
        if (request.Parameters.GetValueOrDefault("homeUrl") is { Length: > 0 } home)
            trail.Add(new JsonObject { ["label"] = view.Say(EngineText("studio.allModules")), ["href"] = home });
        if (module is not null && ModuleUrl(view, request) is { } url) trail.Add(new JsonObject { ["label"] = TitleOf(view, module), ["href"] = url });
        return trail;
    }

    private static string? ModuleUrl(StudioView view, GridDataRequest request)
        => request.Parameters.GetValueOrDefault("moduleUrl") is { Length: > 0 } template ? view.Fill(template, Uri.EscapeDataString) : null;

    private static JsonArray Marks(StudioView view, DefinitionSummary? module, GridDataRequest request, int changes)
    {
        var problems = view.Problems;
        var marks = new JsonArray();
        var (state, tone) = view.Served.Row.PublishedVersion is null
            ? (view.Say(EngineText("definition.notPublishedYet")), "neutral") : (view.Say(EngineText("changeSet.status.published")), "success");
        marks.Add(StudioView.Mark(state, tone));
        if (changes > 0)
            marks.Add(StudioView.Mark(view.Say(EngineText(changes == 1 ? "studio.draftOneChange" : "studio.draftChanges", changes)), "warning"));
        if (problems > 0)
            marks.Add(StudioView.Mark(view.Say(EngineText(problems == 1 ? "studio.oneProblem" : "studio.problems", problems)), "danger",
                view.Fill(request.Parameters.GetValueOrDefault("problemsUrl") ?? "", Uri.EscapeDataString)));
        if (module is { HasDraft: true })
            marks.Add(StudioView.Mark(view.Say(EngineText("studio.moduleChanged")), "info", ModuleUrl(view, request)));
        return marks;
    }

    private static JsonObject Notice(string text, string tone, string? url, string label)
    {
        var notice = new JsonObject { ["text"] = text, ["tone"] = tone };
        if (url is { Length: > 0 }) (notice["url"], notice["urlLabel"]) = (url, label);
        return notice;
    }

    private static async Task<string?> PageAsync(IServiceProvider services, StudioView view, string? template, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(template)) return null;
        var reference = view.Fill(template, text => text);
        var (_, payload) = await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), reference, ct);
        return payload?.Root is { } model && services.GetService<IDefinitionStore>() is { } store
            ? await ModelUsersPage.FindAsync(store, services.GetService<IDefinitionImpact>(), ServedDefinitions.Plain(reference).Split(':', 3)[^1], model, ct)
                : null;
    }
}
