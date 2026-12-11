using System.Globalization;
using System.Text.Json;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Api.V1;

namespace PEMS.Web.Definitions;

// SCRUM-1257 (W2-A of SCRUM-1250, design §3.4a): the change sets in the UI. The pages (change-sets, change-set, change-set-queue), their data sources and actions are definitions; these are the
// providers and handlers they name. The right to call an action is the permission of its definition: Definitions.Edit to send a set to publish, send it back and rename it, Definitions.Approve
// (SystemAdmin only by default, permission set definition-studio-access) to publish, undo and export. An editor sends and renames only a set they own; whoever holds Definitions.Approve may
// do it for any set, and may publish a set they edited themselves (no two-person rule).

internal static class ChangeSetRows
{
    public static string Status(string status, string culture) => (status switch
    {
        ChangeSetStatus.Open => new ChangeSetText("Open", "باز"),
        ChangeSetStatus.Ready => new ChangeSetText("Ready to publish", "آمادهٔ انتشار"),
        ChangeSetStatus.Published => new ChangeSetText("Published", "منتشرشده"),
        ChangeSetStatus.Undone => new ChangeSetText("Undone", "برگردانده‌شده"),
        "draft" => new ChangeSetText("Draft", "پیش‌نویس"),
        "retired" => new ChangeSetText("Replaced", "جایگزین‌شده"),
        _ => new ChangeSetText(status, status),
    }).In(culture);

    public static string Section(string section, string culture) => (section switch
    {
        ChangeSetSections.Validation => new ChangeSetText("Validation", "اعتبارسنجی"),
        ChangeSetSections.Impact => new ChangeSetText("Impact", "اثر"),
        ChangeSetSections.Preview => new ChangeSetText("Preview", "پیش‌نمایش"),
        ChangeSetSections.Sql => new ChangeSetText("Planned SQL", "SQL برنامه‌ریزی‌شده"),
        _ => new ChangeSetText(section, section),
    }).In(culture);

    public static string Severity(string severity, string culture) => (severity switch
    {
        "ok" => new ChangeSetText("OK", "درست"),
        "info" => new ChangeSetText("Info", "آگاهی"),
        "warning" => new ChangeSetText("Warning", "هشدار"),
        "blocked" => new ChangeSetText("Blocks the publish", "مانع انتشار"),
        _ => new ChangeSetText(severity, severity),
    }).In(culture);

    public static int? Id(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static string Time(DateTime? at) => at?.ToString("s", CultureInfo.InvariantCulture) ?? "";

    public static IReadOnlyList<object> Page(IEnumerable<object> rows, GridDataRequest request)
        => rows.Skip(Math.Max(0, request.Grid.Page - 1) * Math.Max(1, request.Grid.PageSize)).Take(Math.Max(1, request.Grid.PageSize)).ToList();

    public static ActionOutcome Outcome(ChangeSetOutcome outcome, string? redirect = null)
        => outcome.Ok ? ActionOutcome.Done(outcome.Message.Text, redirect) : ActionOutcome.Refused(outcome.Message.Text);

    public static readonly ActionOutcome NoSet = ActionOutcome.Refused("id", TranslatableText.Of(("en", "Choose a change set."), ("fa", "یک بستهٔ تغییر انتخاب کنید.")));
}

/// <summary>
/// <c>change-sets</c>: the change sets as rows (newest first): <c>id</c>, <c>name</c>, <c>description</c>, <c>owner</c>, <c>status</c>, <c>statusText</c>, <c>items</c>, <c>createdAt</c>,
/// <c>publishedBy</c>, <c>publishedAt</c> and what may be done (<c>canReady</c>, <c>canPublish</c>, <c>canSendBack</c>, <c>canUndo</c>, <c>canExport</c>). Filters <c>status</c>, <c>owner</c>
/// (<c>me</c> is the user) and <c>id</c> (one set, for the buttons of its page); the search matches name, owner and description. SCRUM-1261: what may be done follows the user's rights as the
/// handlers check them: publish, undo and export need Definitions.Approve; send and send back need the set to be the user's own, or Definitions.Approve.
/// </summary>
public sealed class ChangeSetsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "change-sets";
    public IReadOnlyCollection<string>? AllowedRoles => null;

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
                ["id"] = s.Id, ["name"] = s.Name, ["description"] = s.Description ?? "", ["owner"] = s.Owner, ["status"] = s.Status, ["statusText"] = ChangeSetRows.Status(s.Status, request.Culture),
                ["items"] = s.Items, ["createdAt"] = ChangeSetRows.Time(s.CreatedAt), ["publishedBy"] = s.PublishedBy ?? "", ["publishedAt"] = ChangeSetRows.Time(s.PublishedAt),
            };
            foreach (var (flag, allowed) in May(s.Status, s.Owner, request.UserName, approve)) row[flag] = allowed;   // SCRUM-1261: a button shows only when it would work
            return (object)row;
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }

    /// <summary>
    /// SCRUM-1261: what a user may do with a set in <paramref name="status"/>, as the handlers check it, so a button shows only when it would work: publish, undo and export need
    /// Definitions.Approve (<paramref name="approve"/>); send and send back need the set to be the user's own, or Definitions.Approve. Pure.
    /// </summary>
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

/// <summary>
/// <c>change-set-items</c>: the definitions of one set (filter <c>id</c>) in publishing order: <c>itemId</c>, <c>kind</c>, <c>key</c>, <c>version</c>, <c>status</c>, <c>statusText</c>,
/// <c>reference</c>, <c>summary</c>, <c>createdBy</c>, <c>createdAt</c>, <c>editUrl</c>, <c>historyUrl</c>.
/// </summary>
public sealed class ChangeSetItemsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "change-set-items";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (ChangeSetRows.Id(WorkbenchRows.FilterValue(request, "id")) is not { } id) return ([], 0);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!await ChangeSetTables.ReadyAsync(db, ct)) return ([], 0);
        var items = await ChangeSetTables.ItemsAsync(db, id, ct);
        var rows = items.Select(i => (object)new Dictionary<string, object?>
        {
            ["itemId"] = i.Id, ["kind"] = i.Kind, ["key"] = i.Key, ["version"] = i.Version, ["status"] = i.Status, ["statusText"] = ChangeSetRows.Status(i.Status, request.Culture),
            ["reference"] = i.Reference, ["summary"] = i.Summary ?? "", ["createdBy"] = i.CreatedBy ?? "", ["createdAt"] = ChangeSetRows.Time(i.CreatedAt),
            ["editUrl"] = $"/p/definition-editor?ref={Uri.EscapeDataString(i.Reference)}&pointer=%2F", ["historyUrl"] = $"/p/definition-history?ref={Uri.EscapeDataString(i.Reference)}",
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }
}

/// <summary>
/// <c>change-set-check</c>: the check of one set (filter <c>id</c>), one row per finding: <c>n</c>, <c>section</c>, <c>sectionText</c>, <c>item</c>, <c>severity</c>, <c>severityText</c>,
/// <c>message</c> (in the language of the request), <c>link</c>, <c>hasLink</c>, <c>sql</c>. Filter <c>section</c> narrows it to one section.
/// </summary>
public sealed class ChangeSetCheckGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "change-set-check";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (ChangeSetRows.Id(WorkbenchRows.FilterValue(request, "id")) is not { } id) return ([], 0);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!await ChangeSetTables.ReadyAsync(db, ct)) return ([], 0);
        var check = await scope.ServiceProvider.GetRequiredService<ChangeSetService>().CheckAsync(id, ct);
        if (check is null) return ([], 0);
        var section = WorkbenchRows.FilterValue(request, "section");
        var rows = check.Findings.Select((f, n) => (Finding: f, N: n + 1)).Where(x => section.Length == 0 || x.Finding.Section == section).Select(x => (object)new Dictionary<string, object?>
        {
            ["n"] = x.N, ["section"] = x.Finding.Section, ["sectionText"] = ChangeSetRows.Section(x.Finding.Section, request.Culture), ["item"] = x.Finding.Item,
            ["severity"] = x.Finding.Severity, ["severityText"] = ChangeSetRows.Severity(x.Finding.Severity, request.Culture), ["message"] = x.Finding.Message.In(request.Culture),
            ["link"] = x.Finding.Link ?? "", ["hasLink"] = !string.IsNullOrEmpty(x.Finding.Link), ["sql"] = x.Finding.Sql ?? "",
        }).ToList();
        return (ChangeSetRows.Page(rows, request), rows.Count);
    }
}

/// <summary>The handlers of the change sets: <c>change-set.ready</c>, <c>.send-back</c>, <c>.publish</c>, <c>.undo</c>, <c>.rename</c> (posted <c>id</c>; rename also <c>name</c> and <c>description</c>).</summary>
public sealed class ChangeSetAction(IServiceScopeFactory scopes, string key) : IActionHandler
{
    public const string Ready = "change-set.ready", SendBack = "change-set.send-back", Publish = "change-set.publish", Undo = "change-set.undo", Rename = "change-set.rename";

    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ChangeSetRows.Id(invocation.Values.GetValueOrDefault("id")) is not { } id) return ChangeSetRows.NoSet;
        var actor = invocation.UserName ?? "system";
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        var set = await ChangeSetTables.ReadyAsync(db, ct) ? await ChangeSetTables.GetAsync(db, id, ct) : null;
        if (set is null) return ActionOutcome.Refused("id", TranslatableText.Of(("en", "The change set does not exist."), ("fa", "بستهٔ تغییر وجود ندارد.")));
        var change = services.GetRequiredService<ChangeSetService>();
        var detail = $"/p/change-set?id={id}";

        if (key is Ready or SendBack or Rename && !string.Equals(set.Owner, actor, StringComparison.OrdinalIgnoreCase)
            && !await services.GetRequiredService<IPermissionService>().HasPermissionAsync(invocation.Roles, "Definitions", "Approve"))
            return ActionOutcome.Refused(TranslatableText.Of(("en", $"Only {set.Owner}, who owns the change set, or an administrator may do this."),
                ("fa", $"این کار را فقط {set.Owner}، صاحب بسته، یا مدیر می‌تواند انجام دهد.")));

        switch (key)
        {
            case Ready: return ChangeSetRows.Outcome(await change.MarkReadyAsync(id, actor, ct));
            case SendBack: return ChangeSetRows.Outcome(await change.SendBackAsync(id, actor, ct));
            case Publish: return ChangeSetRows.Outcome(await change.PublishAsync(id, actor, ct), detail);
            case Undo: return ChangeSetRows.Outcome(await change.UndoAsync(id, actor, ct), detail);
            case Rename:
                var name = invocation.Values.GetValueOrDefault("name")?.Trim();
                if (string.IsNullOrEmpty(name) || name.Length > 200)
                    return ActionOutcome.Refused("name", TranslatableText.Of(("en", "Write a name of up to 200 characters."), ("fa", "نامی تا ۲۰۰ نویسه بنویسید.")));
                var description = invocation.Values.GetValueOrDefault("description")?.Trim();
                return await ChangeSetTables.RenameAsync(db, id, name, string.IsNullOrEmpty(description) ? null : description, actor, ct)
                    ? ActionOutcome.Done(TranslatableText.Of(("en", "The change set was renamed."), ("fa", "نام بسته تغییر کرد.")), detail)
                    : ActionOutcome.Refused(TranslatableText.Of(("en", "Only an open or ready change set can be renamed."), ("fa", "فقط بستهٔ باز یا آماده را می‌توان دوباره نام‌گذاری کرد.")));
            default: return ChangeSetRows.NoSet;
        }
    }
}

/// <summary>
/// <c>change-set.export</c>: a published (or undone) set as one definition package (<c>pems.definitions/1</c>, the same file as <c>definition.export</c>), the versions the set published in
/// publishing order. Imported anywhere through the definition import, it becomes drafts in the importer's open change set and so goes through the same check and publish.
/// </summary>
public sealed class ChangeSetExportAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "change-set.export";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (ChangeSetRows.Id(invocation.Values.GetValueOrDefault("id")) is not { } id) return ChangeSetRows.NoSet;
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var set = await ChangeSetTables.ReadyAsync(db, ct) ? await ChangeSetTables.GetAsync(db, id, ct) : null;
        if (set is null) return ChangeSetRows.NoSet;
        if (set.Status is not (ChangeSetStatus.Published or ChangeSetStatus.Undone))
            return ActionOutcome.Refused("id", TranslatableText.Of(("en", "Only a published change set can be exported."), ("fa", "فقط بستهٔ منتشرشده خروجی می‌گیرد.")));
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var items = new List<DefinitionPackageItemResource>();
        var format = "pems.definitions/1";
        foreach (var item in (await ChangeSetTables.ItemsAsync(db, id, ct)).Where(i => i.Status != "draft"))
        {
            var defId = await HistoryRows.FindAsync(definitions, item.Reference, ct);
            var exported = defId is null ? null : await definitions.ExportAsync(defId.Value, item.Version, ct);
            if (exported is not { Success: true })
                return ActionOutcome.Refused("id", TranslatableText.Of(("en", $"{item.Reference} version {item.Version} no longer exists."), ("fa", $"نسخهٔ {item.Version} از {item.Reference} دیگر نیست.")));
            format = exported.Value!.Format;
            items.AddRange(exported.Value.Items.Select(i => new DefinitionPackageItemResource(i.Kind, i.Key, i.AppKey, JsonDocument.Parse(i.TitleJson).RootElement.Clone(),
                i.DescriptionJson is null ? null : JsonDocument.Parse(i.DescriptionJson).RootElement.Clone(), JsonDocument.Parse(i.PayloadJson).RootElement.Clone(), i.ContentHash, i.VersionNumber)));
        }
        if (items.Count == 0) return ActionOutcome.Refused("id", TranslatableText.Of(("en", "The change set published nothing."), ("fa", "این بسته چیزی منتشر نکرده است.")));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new DefinitionPackageResource(format, DateTime.UtcNow, items), PackageJson.Options);
        return ActionOutcome.Download(new FileResult(bytes, $"change-set-{id}.pems-definition.json", "application/json"));
    }
}
