using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The change sets in the UI. An editor sends and renames only a set they own; whoever holds Definitions.Approve may do it for any set, and may publish a set
// they edited themselves (no two-person rule).

internal static class ChangeSetRows
{
    // the names are engine texts of default-texts.json (changeSet.status.*, changeSet.section.*, changeSet.severity.*); an unknown value shows as is
    public static string Status(string status, string culture) => Name("changeSet.status.", status, culture);

    public static string Section(string section, string culture) => Name("changeSet.section.", section, culture);

    public static string Severity(string severity, string culture) => Name("changeSet.severity.", severity, culture);

    private static string Name(string prefix, string value, string culture)
        => DefaultTexts.Find(prefix + value) is { } text ? ChangeSetText.From(text).In(culture) : value;

    public static int? Id(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static string Time(DateTime? at) => at is { } utc ? Clock.Local(utc).ToString("s", CultureInfo.InvariantCulture) : "";

    public static IReadOnlyList<object> Page(IEnumerable<object> rows, GridDataRequest request)
        => rows.Skip(Math.Max(0, request.Grid.Page - 1) * Math.Max(1, request.Grid.PageSize)).Take(Math.Max(1, request.Grid.PageSize)).ToList();

    public static ActionOutcome Outcome(ChangeSetOutcome outcome, string? redirect = null)
        => outcome.Ok ? ActionOutcome.Done(outcome.Message.Text, redirect) : ActionOutcome.Refused(outcome.Message.Text);

    public static ActionOutcome NoSet => ActionOutcome.Refused("id", EngineText("changeSet.chooseChangeSet"));
}

/// <summary><c>change-sets</c>: the change sets as rows (newest first).</summary>
public sealed class ChangeSetsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("change-sets"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!await ChangeSetTables.ReadyAsync(db, ct)) return ([], 0);
        var status = WorkbenchRows.FilterValue(request, "status");
        var owner = WorkbenchRows.FilterValue(request, "owner");
        if (owner == "me") owner = request.UserName ?? "";
        var sets = await ChangeSetTables.ListAsync(db, status.Length == 0 ? null : status, owner.Length == 0 ? null : owner, ct);
        if (WorkbenchRows.FilterValue(request, "id") is { Length: > 0 } one) sets = sets.Where(s => ChangeSetRows.Id(one) == s.Id).ToList();
        var approve = await scope.ServiceProvider.GetRequiredService<IPermissionService>().HasPermissionAsync(request.Roles, "Definitions", "Approve");
        var search = request.Grid.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
            sets = sets.Where(s => s.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || s.Owner.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (s.Description ?? "").Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        var rows = sets.Select(s =>
        {
            var row = new Dictionary<string, object?>
            {
                ["id"] = s.Id, ["name"] = s.Name, ["description"] = s.Description
                    ?? "", ["owner"] = s.Owner, ["status"] = s.Status, ["statusText"] = ChangeSetRows.Status(s.Status, request.Culture),
                ["items"] = s.Items, ["createdAt"] = ChangeSetRows.Time(s.CreatedAt), ["publishedBy"] = s.PublishedBy
                    ?? "", ["publishedAt"] = ChangeSetRows.Time(s.PublishedAt),
            };
            foreach (var (flag, allowed) in May(s.Status, s.Owner, request.UserName, approve)) row[flag] = allowed;   // a button shows only when it would work
            return (object)row;
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }

    /// <summary>What a user may do with a set in <paramref name="status"/>, as the handlers check it, so a button shows only when it would work: publish, undo
    /// and export need Definitions.Approve (<paramref name="approve"/>). Pure.</summary>
    public static IReadOnlyDictionary<string, bool> May(string status, string owner, string? user, bool approve)
    {
        var mine = approve || string.Equals(owner, user, StringComparison.OrdinalIgnoreCase);
        return new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["canReady"] = status == ChangeSetStatus.Open && mine,
            ["canPublish"] = approve && (status == ChangeSetStatus.Open || status == ChangeSetStatus.Ready),
            ["canSendBack"] = status == ChangeSetStatus.Ready && mine,
            ["canUndo"] = approve && status == ChangeSetStatus.Published,
            ["canExport"] = approve && (status == ChangeSetStatus.Published || status == ChangeSetStatus.Undone),
        };
    }
}

/// <summary><c>change-set-items</c>: the definitions of one set (filter <c>id</c>) in publishing order.</summary>
public sealed class ChangeSetItemsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("change-set-items"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (ChangeSetRows.Id(WorkbenchRows.FilterValue(request, "id")) is not { } id) return ([], 0);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!await ChangeSetTables.ReadyAsync(db, ct)) return ([], 0);
        var items = await ChangeSetTables.ItemsAsync(db, id, ct);
        var rows = items.Select(i => (object)new Dictionary<string, object?>
        {
            ["itemId"] = i.Id, ["kind"] = i.Kind, ["key"] = i.Key, ["version"] = i.Version, ["status"] = i.Status,
                ["statusText"] = ChangeSetRows.Status(i.Status, request.Culture),
            ["reference"] = i.Reference, ["summary"] = i.Summary ?? "", ["createdBy"] = i.CreatedBy ?? "", ["createdAt"] = ChangeSetRows.Time(i.CreatedAt),
            ["editUrl"] = $"/p/definition-editor?ref={Uri.EscapeDataString(i.Reference)}&pointer=%2F",
                ["historyUrl"] = $"/p/definition-history?ref={Uri.EscapeDataString(i.Reference)}",
            ["previewUrl"] = i.Status == ChangeSetItemStatus.Draft ? DefinitionEditorLinks.Preview(i.Reference, id)
                : $"{DefinitionEditorLinks.Preview(i.Reference)}&version={i.Version}",
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }
}

/// <summary><c>change-set-check</c>: the check of one set (filter <c>id</c>), one row per finding.</summary>
public sealed class ChangeSetCheckGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("change-set-check"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (ChangeSetRows.Id(WorkbenchRows.FilterValue(request, "id")) is not { } id) return ([], 0);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!await ChangeSetTables.ReadyAsync(db, ct)) return ([], 0);
        var check = await scope.ServiceProvider.GetRequiredService<ChangeSetService>().CheckAsync(id, ct);
        if (check is null) return ([], 0);
        var section = WorkbenchRows.FilterValue(request, "section");
        var rows = check.Findings.Select((f, n) => (Finding: f, N: n + 1)).Where(x => section.Length == 0 || x.Finding.Section == section)
            .Select(x => (object)new Dictionary<string, object?>
        {
            ["n"] = x.N, ["section"] = x.Finding.Section, ["sectionText"] = ChangeSetRows.Section(x.Finding.Section, request.Culture),
                ["item"] = x.Finding.Item,
            ["severity"] = x.Finding.Severity, ["severityText"] = ChangeSetRows.Severity(x.Finding.Severity, request.Culture),
                ["message"] = x.Finding.Message.In(request.Culture),
            ["link"] = x.Finding.Link ?? "", ["hasLink"] = !string.IsNullOrEmpty(x.Finding.Link), ["sql"] = x.Finding.Sql ?? "",
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }
}

/// <summary>A step on the change set of the posted <c>id</c>; with <paramref name="ownerOnly"/> it is for the owner of the set and for
/// who may approve.</summary>
public abstract class ChangeSetAction(IServiceScopeFactory scopes, string key, bool ownerOnly = false) : DefinitionHandler(key), IActionHandler
{
    public const string Ready = "change-set.ready", SendBack = "change-set.send-back", Publish = "change-set.publish", Undo = "change-set.undo",
        Rename = "change-set.rename";

    protected sealed record Step(PEMSDbContext Db, ChangeSetService Change, int Id, string Actor, IReadOnlyDictionary<string, string?> Values)
    {
        public string Detail => $"/p/change-set?id={Id}";
    }

    protected abstract Task<ActionOutcome> RunAsync(Step step, CancellationToken ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ChangeSetRows.Id(invocation.Values.GetValueOrDefault("id")) is not { } id) return ChangeSetRows.NoSet;
        var actor = invocation.UserName ?? "system";
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        var set = await ChangeSetTables.ReadyAsync(db, ct) ? await ChangeSetTables.GetAsync(db, id, ct) : null;
        if (set is null) return ActionOutcome.Refused("id", EngineText("changeSet.changeSetDoesNotExist"));
        if (ownerOnly && !string.Equals(set.Owner, actor, StringComparison.OrdinalIgnoreCase)
            && !await services.GetRequiredService<IPermissionService>().HasPermissionAsync(invocation.Roles, "Definitions", "Approve"))
            return ActionOutcome.Refused(EngineText("changeSet.onlyWhoOwnsChangeSet", set.Owner));
        return await RunAsync(new(db, services.GetRequiredService<ChangeSetService>(), id, actor, invocation.Values), ct);
    }
}

public sealed class ChangeSetReadyAction(IServiceScopeFactory scopes) : ChangeSetAction(scopes, Ready, ownerOnly: true)
{
    protected override async Task<ActionOutcome> RunAsync(Step step, CancellationToken ct)
        => ChangeSetRows.Outcome(await step.Change.MarkReadyAsync(step.Id, step.Actor, ct));
}

public sealed class ChangeSetSendBackAction(IServiceScopeFactory scopes) : ChangeSetAction(scopes, SendBack, ownerOnly: true)
{
    protected override async Task<ActionOutcome> RunAsync(Step step, CancellationToken ct)
        => ChangeSetRows.Outcome(await step.Change.SendBackAsync(step.Id, step.Actor, ct));
}

public sealed class ChangeSetPublishAction(IServiceScopeFactory scopes) : ChangeSetAction(scopes, Publish)
{
    protected override async Task<ActionOutcome> RunAsync(Step step, CancellationToken ct)
        => ChangeSetRows.Outcome(await step.Change.PublishAsync(step.Id, step.Actor, ct), step.Detail);
}

public sealed class ChangeSetUndoAction(IServiceScopeFactory scopes) : ChangeSetAction(scopes, Undo)
{
    protected override async Task<ActionOutcome> RunAsync(Step step, CancellationToken ct)
        => ChangeSetRows.Outcome(await step.Change.UndoAsync(step.Id, step.Actor, ct), step.Detail);
}

/// <summary>Takes the posted <c>name</c> and <c>description</c>.</summary>
public sealed class ChangeSetRenameAction(IServiceScopeFactory scopes) : ChangeSetAction(scopes, Rename, ownerOnly: true)
{
    protected override async Task<ActionOutcome> RunAsync(Step step, CancellationToken ct)
    {
        var name = step.Values.GetValueOrDefault("name")?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200) return ActionOutcome.Refused("name", EngineText("changeSet.writeNameUpCharacters"));
        var description = step.Values.GetValueOrDefault("description")?.Trim();
        return await ChangeSetTables.RenameAsync(step.Db, step.Id, name, string.IsNullOrEmpty(description) ? null : description, step.Actor, ct)
            ? ActionOutcome.Done(EngineText("changeSet.changeSetRenamed"), step.Detail)
            : ActionOutcome.Refused(EngineText("changeSet.onlyOpenOrReadyChange"));
    }
}

/// <summary><c>change-set.export</c>: a published (or undone) set as one definitions package of the migrator (through <see cref="IDefinitionPackages"/>), the
/// versions the set published in publishing order.</summary>
public sealed class ChangeSetExportAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "change-set.export";

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ChangeSetRows.Id(invocation.Values.GetValueOrDefault("id")) is not { } id) return ChangeSetRows.NoSet;
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var set = await ChangeSetTables.ReadyAsync(db, ct) ? await ChangeSetTables.GetAsync(db, id, ct) : null;
        if (set is null) return ChangeSetRows.NoSet;
        if (set.Status is not (ChangeSetStatus.Published or ChangeSetStatus.Undone))
            return ActionOutcome.Refused("id", EngineText("changeSet.onlyPublishedChangeSetCan"));
        var versions = (await ChangeSetTables.ItemsAsync(db, id, ct)).Where(i => i.Status != ChangeSetItemStatus.Draft)
            .Select(i => new DefinitionVersionRef(i.Reference, i.Version)).ToList();
        if (versions.Count == 0) return ActionOutcome.Refused("id", EngineText("changeSet.changeSetPublishedNothing"));
        var package = await scope.ServiceProvider.GetRequiredService<IDefinitionPackages>().ExportAsync(versions, $"change-set-{id}", ct);
        return package.Ok ? ActionOutcome.Download(new FileResult(package.Bytes!, package.FileName, package.ContentType))
            : ActionOutcome.Refused("id", PEMS.Web.Services.DefinitionPackages.Text(package.Problem!));
    }
}
