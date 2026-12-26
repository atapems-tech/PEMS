using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1257 (W2-A of SCRUM-1250, design §3.4a): the change set, checked as a whole, published in one transaction, undone as a whole. Check: the validation of every draft together (a reference or a
// parent that is in the same set counts), the impact report, preview links and the planned SQL (the applier's dry run). Publish: every draft published, the schema of every module the set touches
// applied, the ledger written with the set and the set marked published, in one database transaction; when any part fails nothing is published and the caches drop what they read inside it.
// Undo: the version each definition had before the set is published again; a definition the set published first is published no more; a field the set added to a model stays as a retired
// (hidden) field, so its column and data are kept. Who may do what is the permission of each action definition (Definitions.Edit to check and send, Definitions.Approve to publish, undo, export).

/// <summary>A text of the change sets in both languages.</summary>
public sealed record ChangeSetText(string En, string Fa)
{
    public TranslatableText Text => TranslatableText.Of(("en", En), ("fa", Fa));

    public string In(string? culture) => culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? Fa : En;

    /// <summary>SCRUM-1279: a text in both languages as a change-set text.</summary>
    public static ChangeSetText From(TranslatableText text) => new(DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa"));

    /// <summary>SCRUM-1279: an engine text of default-texts.json by key, its placeholders filled (<see cref="DefaultTexts.Format"/>).</summary>
    public static ChangeSetText Of(string key, params object?[] args) => From(DefaultTexts.Format(key, args));
}

/// <summary>The sections of the check page.</summary>
public static class ChangeSetSections
{
    public const string Validation = "validation", Impact = "impact", Preview = "preview", Sql = "sql";

    public static readonly IReadOnlyList<string> All = [Validation, Impact, Preview, Sql];
}

/// <summary>SCRUM-1279: the severities of a finding; a <see cref="Blocked"/> finding stops the publish.</summary>
public static class ChangeSetSeverities
{
    public const string Ok = "ok", Info = "info", Warning = "warning", Blocked = "blocked";

    public static readonly IReadOnlyList<string> All = [Ok, Info, Warning, Blocked];
}

/// <summary>One line of the check: its section, the item (kind and key, or the SQL target), <c>ok</c>, <c>info</c>, <c>warning</c> or <c>blocked</c>, the message, a link and the SQL.</summary>
public sealed record ChangeSetFinding(string Section, string Item, string Severity, ChangeSetText Message, string? Link = null, string? Sql = null);

/// <summary>What the check of a set found; a finding that is <c>blocked</c> stops the publish.</summary>
public sealed record ChangeSetCheck(ChangeSetRow Set, IReadOnlyList<ChangeSetItem> Items, IReadOnlyList<ChangeSetFinding> Findings)
{
    public IReadOnlyList<ChangeSetItem> Drafts => Items.Where(i => i.Status == ChangeSetItemStatus.Draft).ToList();

    public bool Blocked => Findings.Any(f => f.Severity == ChangeSetSeverities.Blocked);

    /// <summary>SCRUM-767: the modules whose schema the set touches (the plan and the publish apply the same ones).</summary>
    public IReadOnlyCollection<string> Modules { get; init; } = [];
}

/// <summary>SCRUM-767: what the check found in the drafts themselves, and what the schema plan needs of them: the modules they touch and the models as the schema reads them.</summary>
public sealed record DraftsCheck(IReadOnlyList<ChangeSetFinding> Findings, IReadOnlyCollection<string> Modules, IReadOnlyList<PublishedDefinition> Models);

/// <summary>What an action on a set did, in both languages.</summary>
public sealed record ChangeSetOutcome(bool Ok, ChangeSetText Message)
{
    public static ChangeSetOutcome Done(string en, string fa) => new(true, new(en, fa));

    public static ChangeSetOutcome Refused(string en, string fa) => new(false, new(en, fa));

    /// <summary>SCRUM-1279: done, with an engine text of default-texts.json.</summary>
    public static ChangeSetOutcome Done(ChangeSetText message) => new(true, message);

    /// <summary>SCRUM-1279: refused, with an engine text of default-texts.json.</summary>
    public static ChangeSetOutcome Refused(ChangeSetText message) => new(false, message);
}

/// <summary>Check, send, publish and undo of one change set; see the note at the top of the file. Scoped: it shares the request's database context (and so its transaction).</summary>
public sealed class ChangeSetService(IServiceProvider services, PEMSDbContext db, IDefinitionService definitions, IDefinitionImpact impact, PEMS.Persistence.Services.DefinitionStore cache,
    ILogger<ChangeSetService> log, IConfiguration? configuration = null) : IDefinitionSetPublisher
{
    /// <summary>How many users and addresses of one draft the check page lists.</summary>
    private const int Listed = 20;

    private static readonly ChangeSetOutcome Missing = ChangeSetOutcome.Refused("The change set does not exist.", "بستهٔ تغییر وجود ندارد.");
    private static readonly ChangeSetOutcome Nothing = ChangeSetOutcome.Refused("The change set holds no draft: there is nothing to publish.", "این بسته پیش‌نویسی ندارد؛ چیزی برای انتشار نیست.");
    private static readonly ChangeSetOutcome Moved = ChangeSetOutcome.Refused("The change set was changed by someone else meanwhile; open it again.", "بسته در این فاصله به دست کس دیگری تغییر کرد؛ دوباره بازش کنید.");

    // ------------------------------------------------------------------ check

    public async Task<ChangeSetCheck?> CheckAsync(int id, CancellationToken ct = default)
    {
        var set = await ChangeSetTables.GetAsync(db, id, ct);
        if (set is null) return null;
        var items = await ChangeSetTables.ItemsAsync(db, id, ct);
        var drafts = items.Where(i => i.Status == ChangeSetItemStatus.Draft).ToList();
        var findings = new List<ChangeSetFinding>();
        if (drafts.Count == 0) findings.Add(new(ChangeSetSections.Validation, "", ChangeSetSeverities.Info, Nothing.Message));
        var found = await CheckDraftsAsync(drafts, ct, id);
        findings.AddRange(found.Findings);

        // 4. the planned SQL: the applier's plan for every module the set touches, nothing is run
        if (found.Modules.Count > 0)
        {
            var plan = await ModelSchemaApplier.PlanAsync(services, found.Modules, found.Models, ct);
            foreach (var change in plan.Planned)
                findings.Add(change.Refusal is { } refusal ? new(ChangeSetSections.Sql, change.Target, ChangeSetSeverities.Blocked, Told(refusal))   // SCRUM-1418
                    : new(ChangeSetSections.Sql, change.Target, ChangeSetSeverities.Info, SqlNote(change.Change), Sql: change.Sql));
            foreach (var problem in plan.Problems.Select(Told))
                findings.Add(new(ChangeSetSections.Sql, "", ChangeSetSeverities.Warning, new($"Not done live: {problem.En}", $"به‌صورت زنده انجام نمی‌شود: {problem.Fa}")));
            if (plan.Planned.Count == 0) findings.Add(new(ChangeSetSections.Sql, "", ChangeSetSeverities.Ok, new("No schema change.", "تغییری در شِما نیست.")));
        }
        return new ChangeSetCheck(set, items, findings) { Modules = found.Modules };
    }

    /// <summary>
    /// SCRUM-767: the check of some drafts as one set, without the tables of the change sets and without the schema plan: validation, impact and preview. It asks the definition service what a
    /// publish of each draft would say (<see cref="IDefinitionService.CheckDraftAsync"/>), so a container is checked member by member and the check and the publish never disagree.
    /// </summary>
    public async Task<DraftsCheck> CheckDraftsAsync(IReadOnlyList<ChangeSetItem> drafts, CancellationToken ct = default, int? set = null)
    {
        var findings = new List<ChangeSetFinding>();
        var members = drafts.Select(d => (d.Kind, d.Key)).ToHashSet();
        var modules = new HashSet<string>(StringComparer.Ordinal);
        var draftModels = new List<PublishedDefinition>();
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, drafts, ct);
        var together = await impact.DraftsOfAsync(ids.Values.ToList(), ct);
        foreach (var d in drafts)
        {
            var item = $"{d.Kind} {d.Key}";
            int? defId = ids.TryGetValue((d.Kind, d.Key), out var stored) ? stored : null;
            var draft = defId is null ? null : await definitions.GetDraftAsync(defId.Value, ct);
            if (draft is not { Success: true })
            {
                findings.Add(new(ChangeSetSections.Validation, item, ChangeSetSeverities.Blocked, ChangeSetText.Of("changeSet.noDraft")));
                continue;
            }
            var payload = draft.Value!.PayloadJson;

            // 1. validation: what the publish itself would refuse (SCRUM-767: the kind's rules, a container's member by member, the platform fields and the keyed checks, SCRUM-1262, for which a
            //    model's open draft counts), and a parent that is neither published nor in the set; a stored container is never served as itself, so it is looked up as a container too
            var answer = await definitions.CheckDraftAsync(defId!.Value, ids.Values, ct);
            IReadOnlyList<DefinitionFieldError> errors = answer.Success ? [] : answer.Errors is { Count: > 0 } told ? told : [new DefinitionFieldError("", "refused", "Def_Err_Type", answer.Code ?? "The draft could not be checked.")];
            foreach (var e in errors)
            {
                var invalid = ChangeSetText.Of("changeSet.invalid", e.Pointer, e.Message);
                var fa = e.MessageFa is null ? invalid.Fa : e.Pointer.Length == 0 ? e.MessageFa : ChangeSetText.Of("changeSet.invalid", e.Pointer, e.MessageFa).Fa;
                findings.Add(new(ChangeSetSections.Validation, item, ChangeSetSeverities.Blocked, invalid with { En = invalid.En.Trim(), Fa = fa }));
            }
            foreach (var (parentKind, parentKey) in Parents(d))
                if (!members.Contains((parentKind, parentKey)) && await cache.GetPublishedAsync(parentKind, parentKey, "core", ct) is null && !(await cache.SectionsAsync(ct)).IsContainer(parentKind, parentKey))
                    findings.Add(new(ChangeSetSections.Validation, item, ChangeSetSeverities.Blocked, ChangeSetText.Of("changeSet.parentMissing", parentKind, parentKey)));
            if (errors.Count == 0) findings.Add(new(ChangeSetSections.Validation, item, ChangeSetSeverities.Ok, new("The draft is valid.", "پیش‌نویس معتبر است.")));

            // 2. impact: the publish precheck (what another draft of the set gives counts as there), a field taken out of a model, and who uses the definition and the members the draft changes
            var flat = DefinitionSections.FlatOf(d.Kind, d.Key, payload);   // SCRUM-767: the container's own old document; null when it only holds others
            var changed = await ChangedAsync(d, defId.Value, payload, ct);
            var report = await impact.PrecheckPublishAsync(defId.Value, together, ct);
            foreach (var i in report.Items.Where(i => i.Severity != "safe" && !InSet(i.Path, members)))
                findings.Add(new(ChangeSetSections.Impact, item, i.Severity == "blocked" ? ChangeSetSeverities.Blocked : ChangeSetSeverities.Warning, new($"{i.Path}: {i.Message}", $"{i.Path}: {i.MessageFa ?? i.Message}")));
            if (flat is not null)
                foreach (var field in await RemovedFieldsAsync(d, flat, ct))
                    findings.Add(new(ChangeSetSections.Impact, item, ChangeSetSeverities.Warning, ChangeSetText.Of("changeSet.fieldRemoved", field)));
            var users = new List<DefinitionUsage>(await impact.UsedByAsync(d.Kind, d.Key, ct));
            foreach (var c in changed.Where(c => (c.Kind, c.Key) != (d.Kind, d.Key))) users.AddRange(await impact.UsedByAsync(c.Kind, c.Key, ct));
            users = users.Distinct().ToList();
            foreach (var u in users.Take(Listed))
                findings.Add(new(ChangeSetSections.Impact, item, ChangeSetSeverities.Info, new($"Used by {u.Kind} {u.Key} ({u.Role}).", $"به کار رفته در {u.Kind} {u.Key} ({u.Role}).")));
            if (users.Count > Listed)
                findings.Add(new(ChangeSetSections.Impact, item, ChangeSetSeverities.Info, new($"And {users.Count - Listed} more users.", $"و {users.Count - Listed} مورد دیگر.")));

            // 3. preview: the draft rendered with every draft of the set (SCRUM-1269), and its address once published
            findings.Add(new(ChangeSetSections.Preview, item, ChangeSetSeverities.Info, new("See the draft as it will look, with sample rows.", "پیش‌نویس را همان‌گونه که خواهد شد، با ردیف‌های نمونه ببینید."),
                DefinitionEditorLinks.Preview(d.Reference, set)));
            foreach (var address in Addresses(d, flat is not null, changed).Take(Listed))
                findings.Add(new(ChangeSetSections.Preview, item, ChangeSetSeverities.Info, new($"Its address once published: {address}", $"نشانی آن پس از انتشار: {address}"), address));

            // the schema reads a module or a model as its own old document: a container that has none (headed by a record type or a page, or a module without settings) plans nothing, as its rows did
            if (flat is not null && d.Kind is (SlugKinds.Module or SlugKinds.Model)) modules.Add(d.Module);
            if (flat is not null && d.Kind == SlugKinds.Model) draftModels.Add(new PublishedDefinition(d.Kind, d.Key, "core", d.Version, flat, draft.Value.Info.ContentHash));
        }
        return new DraftsCheck(findings, modules, draftModels);
    }

    /// <summary>SCRUM-767: the definitions the draft changes, adds or removes, by old kind and key, against the published version of its row.</summary>
    private async Task<IReadOnlyList<ChangedDefinition>> ChangedAsync(ChangeSetItem d, int defId, string payload, CancellationToken ct)
        => DefinitionMembers.Changed(d.Kind, d.Key, await PublishedAsync(defId, ct), payload);

    /// <summary>The payload of the published version of a row, or null.</summary>
    private async Task<string?> PublishedAsync(int defId, CancellationToken ct)
    {
        var detail = await definitions.GetAsync(defId, ct);
        return detail.Success && detail.Value!.Summary.PublishedVersion is { } v && await definitions.GetVersionAsync(defId, v, ct) is { Success: true } now ? now.Value!.PayloadJson : null;
    }

    /// <summary>SCRUM-767: the addresses of a draft once published: its own when it is served as itself, then those of the pages and forms it changes or adds in its container.</summary>
    public static IEnumerable<string> Addresses(ChangeSetItem d, bool served, IEnumerable<ChangedDefinition> changed)
        => (served && Address(d) is { } own ? new[] { own } : [])
            .Concat(changed.Where(c => c.After is not null && (c.Kind is "page" or "form")).Select(c => (c.Kind == "page" ? "/p/" : "/f/") + c.Key)).Distinct(StringComparer.Ordinal);

    /// <summary>The definitions a draft hangs on: a module for every model, screen and workflow, and the model of a model screen and of a workflow.</summary>
    public static IEnumerable<(string Kind, string Key)> Parents(ChangeSetItem d)
    {
        if (d.Kind == SlugKinds.Module) yield break;
        yield return (SlugKinds.Module, d.Module);
        if (d.Kind is SlugKinds.Screen or SlugKinds.Workflow && !string.IsNullOrEmpty(d.Model)) yield return (SlugKinds.Model, Slug.Address(d.Module, d.Model));
    }

    /// <summary>True when an impact finding is a missing reference (<c>/references/kind/key</c>) to another draft of the same set.</summary>
    public static bool InSet(string path, IReadOnlySet<(string Kind, string Key)> members)
    {
        const string prefix = "/references/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var rest = path[prefix.Length..];
        var slash = rest.IndexOf('/');
        return slash > 0 && members.Contains((rest[..slash], rest[(slash + 1)..]));
    }

    /// <summary>The address of a definition once published (design §3.4d): <c>/m</c>, <c>/m/x</c>, <c>/m/x/s</c> or <c>/m/s</c>; a workflow at its model.</summary>
    public static string? Address(ChangeSetItem d) => d.Kind switch
    {
        SlugKinds.Module => "/" + d.Module,
        SlugKinds.Model => $"/{d.Module}/{d.Slug}",
        SlugKinds.Screen => string.IsNullOrEmpty(d.Model) ? $"/{d.Module}/{d.Slug}" : $"/{d.Module}/{d.Model}/{d.Slug}",
        SlugKinds.Workflow when !string.IsNullOrEmpty(d.Model) => $"/{d.Module}/{d.Model}",
        _ => null,
    };

    /// <summary>SCRUM-1418: a message of the schema (<c>en | fa</c>, or one text for both) in both languages.</summary>
    private static ChangeSetText Told(string message) => message.Split(" | ", 2) is [var en, var fa] ? new(en, fa) : new(message, message);

    public static ChangeSetText SqlNote(string change) => change switch
    {
        "create-schema" => new("Creates the schema of the module.", "شِمای ماژول را می‌سازد."),
        "create-table" => new("Creates the table of the model.", "جدول مدل را می‌سازد."),
        "add-column" => new("Adds a column (empty for the rows there are).", "ستونی می‌افزاید (برای ردیف‌های موجود خالی)."),
        "add-index" => new("Adds an index.", "نمایه‌ای می‌افزاید."),
        "widen-column" => new("Widens a column; no value is lost.", "ستونی را پهن‌تر می‌کند؛ مقداری از دست نمی‌رود."),
        "drop-index" => new("Takes an index off a column whose type changes; it is made again on the new column.", "نمایه را از ستونی که نوعش تغییر می‌کند برمی‌دارد؛ روی ستون تازه دوباره ساخته می‌شود."),
        "rename-column" => new("Keeps the old column with all its values under an archive name.", "ستون پیشین را با همه مقدارهایش با نام بایگانی نگه می‌دارد."),
        "add-default" => new("Gives an old column that must have a value a default, so new rows can be saved.", "به ستون پیشینی که باید مقدار داشته باشد مقدار پیش‌فرض می‌دهد تا ردیف‌های تازه ذخیره شوند."),
        "fill-column" => new("Fills the new column with the values that fit the new type; the others stay in the old column.", "ستون تازه را با مقدارهایی که در نوع تازه جا می‌شوند پر می‌کند؛ بقیه در ستون پیشین می‌مانند."),
        _ => new(change, change),
    };

    /// <summary>The fields of the published model that its draft no longer has (a removal waits for a release; the design retires a field instead).</summary>
    private async Task<IReadOnlyList<string>> RemovedFieldsAsync(ChangeSetItem d, string payload, CancellationToken ct)
    {
        if (d.Kind != SlugKinds.Model || await cache.GetPublishedAsync(SlugKinds.Model, d.Key, "core", ct) is not { } published) return [];
        try
        {
            var now = Slug.SlugsIn((JsonNode.Parse(payload) as JsonObject)?["fields"]).ToHashSet(StringComparer.Ordinal);
            return Slug.SlugsIn((JsonNode.Parse(published.PayloadJson) as JsonObject)?["fields"]).Where(f => !now.Contains(f)).ToList();
        }
        catch (JsonException) { return []; }
    }

    // ------------------------------------------------------------------ send and send back

    /// <summary>A non-admin editor sends an open set that passes the check to the administrators' queue (status ready).</summary>
    public async Task<ChangeSetOutcome> MarkReadyAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status != ChangeSetStatus.Open) return ChangeSetOutcome.Refused("Only an open change set can be sent to be published.", "فقط بستهٔ باز را می‌توان برای انتشار فرستاد.");
        if (check.Drafts.Count == 0) return Nothing;
        if (check.Blocked) return BlockedBy(check);
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Open], ChangeSetStatus.Ready, actor, ct)
            ? ChangeSetOutcome.Done("The change set is ready to publish and waits in the administrators' queue.", "بسته آمادهٔ انتشار است و در صف مدیران منتظر است.")
            : Moved;
    }

    /// <summary>A ready set goes back to open (its author changes it, or an administrator sends it back).</summary>
    public async Task<ChangeSetOutcome> SendBackAsync(int id, string actor, CancellationToken ct = default)
    {
        if (await ChangeSetTables.GetAsync(db, id, ct) is null) return Missing;
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Ready], ChangeSetStatus.Open, actor, ct)
            ? ChangeSetOutcome.Done("The change set is open again.", "بسته دوباره باز است.")
            : ChangeSetOutcome.Refused("Only a change set that is ready to publish can be sent back.", "فقط بستهٔ آمادهٔ انتشار را می‌توان برگرداند.");
    }

    // ------------------------------------------------------------------ publish

    /// <summary>
    /// Publishes every draft of an open or ready set that passes the check, applies the schema of the modules it touches, writes the ledger with the set and marks it published, in one
    /// transaction; when any part fails nothing is published. An administrator may publish a set they edited themselves.
    /// </summary>
    public async Task<ChangeSetOutcome> PublishAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status is not (ChangeSetStatus.Open or ChangeSetStatus.Ready))
            return ChangeSetOutcome.Refused("Only an open or ready change set can be published.", "فقط بستهٔ باز یا آماده منتشر می‌شود.");
        var drafts = check.Drafts.OrderBy(d => ChangeSetTables.Order(d.Kind)).ToList();
        if (drafts.Count == 0) return Nothing;
        if (check.Blocked) return BlockedBy(check);
        if (await SecondPersonAsync(drafts, actor, ct) is { } waits) return waits;
        var modules = check.Modules;

        var failure = await InTransactionAsync(id, actor, async (scope, rolledBack, changed) =>
        {
            if (await PublishDraftsAsync(drafts, actor, scope, changed, ct) is { } refused) return refused;
            if (await ApplySchemaAsync(id, modules, actor, rolledBack, "published", ct) is { } failed) return failed;
            return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Open, ChangeSetStatus.Ready], ChangeSetStatus.Published, actor, ct) ? null : Moved;
        }, ct);
        return failure ?? ChangeSetOutcome.Done(ChangeSetText.Of("changeSet.published", drafts.Count, modules.Count));
    }

    /// <summary>The schema of the modules a set touches, in its transaction; a change that failed refuses the set (<paramref name="rolledBack"/> then notes what the ledger tells).</summary>
    private async Task<ChangeSetOutcome?> ApplySchemaAsync(int id, IReadOnlyCollection<string> modules, string actor, List<SchemaResult> rolledBack, string done, CancellationToken ct)
    {
        var run = await ModelSchemaApplier.ApplyModulesAsync(services, modules, actor, id, ct);
        if (run.Failed)
        {
            rolledBack.AddRange(run.Done);
            var first = run.Done.First(r => r.Result == "failed");
            return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.schemaFailed", first.Change.Change, first.Change.Target, first.Error));
        }
        if (run.Problems.FirstOrDefault(p => !InstallNote.Is(p)) is { } waits) await InstallRecord.ReopenAsync(db, $"change set {id} was {done}: {waits}", ct);   // SCRUM-1397: the next start tries it again
        return null;
    }

    /// <summary>Publishes the open draft of each item in the running transaction, and collects what each of them changes; the first refusal, or null.</summary>
    public async Task<ChangeSetOutcome?> PublishDraftsAsync(IReadOnlyList<ChangeSetItem> drafts, string actor, DefinitionPublishScope scope, List<ChangedDefinition> changed, CancellationToken ct = default)
    {
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, drafts, ct);
        scope.Drafts = ids.Values.ToList();   // as the check saw them: a definition may move from one draft of the set to another
        foreach (var d in drafts)
        {
            int? defId = ids.TryGetValue((d.Kind, d.Key), out var stored) ? stored : null;
            var draft = defId is null ? null : await definitions.GetDraftAsync(defId.Value, ct);
            if (draft is not { Success: true }) return ChangeSetOutcome.Refused($"{d.Reference}: the draft is gone.", $"{d.Reference}: پیش‌نویس دیگر نیست.");
            changed.AddRange(await ChangedAsync(d, defId!.Value, draft.Value!.PayloadJson, ct));
            if (Refusal(d, await definitions.PublishAsync(defId.Value, draft.Value.Info.Revision, actor, ct)) is { } refused) return refused;
            if (ScopeRefusal(scope) is { } failed) return failed;
        }
        return null;
    }

    /// <summary>
    /// SCRUM-767: the two-person rule (SCRUM-808) of the definitions a container holds: a protected form, page, action, permission set and so on that a draft of the set changes is published by
    /// another person than the one who made the draft, as before it moved into its container. The module, model, screen or workflow itself has no such rule in a change set.
    /// </summary>
    public async Task<ChangeSetOutcome?> SecondPersonAsync(IReadOnlyList<ChangeSetItem> drafts, string actor, CancellationToken ct = default)
    {
        var setting = configuration?["Definitions:ProtectedDefinitions"];
        if (string.IsNullOrWhiteSpace(setting)) return null;
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, drafts, ct);
        foreach (var d in drafts)
            if (ids.TryGetValue((d.Kind, d.Key), out var defId) && await TwoPersonPublish.WaitsForAsync(definitions, setting, defId, actor, membersOnly: true, ct) is { } waits)
                return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.secondPerson", d.Reference, waits));
        return null;
    }

    // ------------------------------------------------------------------ one definition (SCRUM-1261)

    /// <summary>
    /// SCRUM-1261: a module, model, screen or workflow published on its own (the workbench, the REST API) goes through the change set that holds its draft (a draft no set holds yet joins the
    /// publisher's open set first): a set with no other draft is checked and published as a whole; out of an open set with other drafts this one is taken and published alone (SCRUM-1420), the others
    /// stay drafts. When it cannot go alone it goes back to its set, and the answer says why. Null when the definition is not published through a change set (another kind or app, no draft, or no change set tables yet).
    /// </summary>
    public async Task<ChangeSetOutcome?> PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct = default)
    {
        var detail = await definitions.GetAsync(definitionId, ct);
        if (!detail.Success) return null;
        var summary = detail.Value!.Summary;
        if (summary.AppKey != "core" || !SlugKinds.DefinitionKinds.Contains(summary.Kind, StringComparer.Ordinal) || !await ChangeSetTables.ReadyAsync(db, ct)) return null;
        var draft = await definitions.GetDraftAsync(definitionId, ct);
        if (!draft.Success) return null;
        var version = draft.Value!;
        var set = await ChangeSetTables.SetOfDraftAsync(db, summary.Kind, summary.Key, version.PayloadJson, version.Info.Number, ct);
        if (set is null)
        {
            var tracked = new DefinitionDraft(summary.Kind, summary.Key, summary.AppKey, version.Info.Number, version.PayloadJson, version.Info.ContentHash, version.Info.ChangeSummary, actor);
            if (!await ChangeSetTables.TrackAsync(db, tracked, ct)) return null;   // an old key that is no slug address stays outside the change sets
            set = await ChangeSetTables.SetOfDraftAsync(db, summary.Kind, summary.Key, version.PayloadJson, version.Info.Number, ct);
            if (set is null) return null;
        }
        var drafts = (await ChangeSetTables.ItemsAsync(db, set.Value, ct)).Where(i => i.Status == ChangeSetItemStatus.Draft).ToList();
        if (drafts.Count == 1) return await PublishAsync(set.Value, actor, ct);
        if ((await ChangeSetTables.GetAsync(db, set.Value, ct))?.Status != ChangeSetStatus.Open)
            return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.inAnotherSet", set, drafts.Count - 1));
        return await PublishAloneAsync(drafts.First(i => i.Kind == summary.Kind && i.Key == summary.Key), set.Value, drafts.Count - 1, actor, ct);
    }

    private async Task<ChangeSetOutcome> PublishAloneAsync(ChangeSetItem draft, int set, int others, string actor, CancellationToken ct)
    {
        var own = await ChangeSetTables.TakeOutAsync(db, draft, actor, ct);
        var done = false;
        try
        {
            var alone = await PublishAsync(own, actor, ct);
            done = alone.Ok;
            return done ? alone : ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.notAlone", alone.Message.Text, others, set));
        }
        finally
        {
            if (!done) await ChangeSetTables.PutBackAsync(db, own, set, CancellationToken.None);
        }
    }

    async Task<DefinitionSetPublish?> IDefinitionSetPublisher.PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct)
    {
        var set = await PublishDefinitionAsync(definitionId, actor, ct);
        return set is null ? null : new DefinitionSetPublish(set.Ok, set.Message.En, set.Message.Fa);
    }

    // ------------------------------------------------------------------ undo

    /// <summary>
    /// Publishes again the version each definition of a published set had before it; a definition the set published first is published no more; a model keeps the fields the set added as retired
    /// (hidden) fields, so no column and no data is lost; SCRUM-1418: a type the set changed changes back with its values. Refused when a definition was published again after the set or has an open draft.
    /// </summary>
    public async Task<ChangeSetOutcome> UndoAsync(int id, string actor, CancellationToken ct = default)
    {
        var set = await ChangeSetTables.GetAsync(db, id, ct);
        if (set is null) return Missing;
        if (set.Status != ChangeSetStatus.Published) return ChangeSetOutcome.Refused("Only a published change set can be undone.", "فقط بستهٔ منتشرشده را می‌توان برگرداند.");
        var items = (await ChangeSetTables.ItemsAsync(db, id, ct)).Where(i => i.Status is ChangeSetItemStatus.Published or ChangeSetItemStatus.Retired).OrderByDescending(i => ChangeSetTables.Order(i.Kind)).ToList();
        if (items.Count == 0) return ChangeSetOutcome.Refused("The change set published nothing to undo.", "این بسته چیزی منتشر نکرده که برگردانده شود.");

        var steps = new List<(ChangeSetItem Item, int DefId, long Revision, int? Previous)>();
        var refusals = new List<ChangeSetText>();
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, items, ct);
        foreach (var item in items)
        {
            int? defId = ids.TryGetValue((item.Kind, item.Key), out var stored) ? stored : null;
            var detail = defId is null ? null : await definitions.GetAsync(defId.Value, ct);
            if (detail is not { Success: true }) { refusals.Add(new($"{item.Reference} no longer exists.", $"{item.Reference} دیگر وجود ندارد.")); continue; }
            var summary = detail.Value!.Summary;
            if (summary.PublishedVersion != item.Version)
            {
                refusals.Add(ChangeSetText.Of("changeSet.versionMoved", item.Reference, summary.PublishedVersion?.ToString() ?? "-", item.Version));
                continue;
            }
            if (summary.HasDraft)
            {
                refusals.Add(new($"{item.Reference} has an open draft; publish or discard it first.", $"{item.Reference} پیش‌نویس باز دارد؛ نخست آن را منتشر کنید یا کنار بگذارید."));
                continue;
            }
            var previous = detail.Value.Versions.Where(v => v.Number < item.Version && v.PublishedAtUtc is not null)
                .OrderByDescending(v => v.PublishedAtUtc).ThenByDescending(v => v.Number).Select(v => (int?)v.Number).FirstOrDefault();
            steps.Add((item, defId!.Value, summary.Revision, previous));
        }
        if (refusals.Count > 0)
            return new ChangeSetOutcome(false, new(string.Join(" ", refusals.Select(r => r.En)), string.Join(" ", refusals.Select(r => r.Fa))));

        var note = $"Undo of change set {id}";
        var failure = await InTransactionAsync(id, actor, async (scope, rolledBack, changed) =>
        {
            scope.Undoing = true;
            foreach (var (item, defId, revision, previous) in steps)
            {
                ChangeSetOutcome? refused;
                var mine = previous is null ? null : await definitions.GetVersionAsync(defId, item.Version, ct);
                if (previous is not { } back)
                    refused = await ChangeSetTables.UnpublishAsync(db, cache, item.Kind, item.Key, actor, ct) ? null
                        : ChangeSetOutcome.Refused($"{item.Reference} could not be taken out of the published set.", $"{item.Reference} از تعریف‌های منتشرشده بیرون برده نشد.");
                else if (item.Kind == SlugKinds.Model) refused = await UndoModelAsync(item, defId, revision, back, actor, note, ct);
                else refused = Refusal(item, await definitions.RollbackAsync(defId, back, revision, actor, ct, note));
                if (refused is not null) return refused;
                if (ScopeRefusal(scope) is { } failed) return failed;
                // SCRUM-767: what the undo changes back (a definition that is published no more has nothing to apply)
                if (mine is { Success: true } && await PublishedAsync(defId, ct) is { } now) changed.AddRange(DefinitionMembers.Changed(item.Kind, item.Key, mine.Value!.PayloadJson, now));
            }
            var modules = steps.Where(s => s.Item.Kind == SlugKinds.Model).Select(s => s.Item.Module).Distinct(StringComparer.Ordinal).ToList();
            if (await ApplySchemaAsync(id, modules, actor, rolledBack, "undone", ct) is { } notApplied) return notApplied;
            return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Published], ChangeSetStatus.Undone, actor, ct) ? null : Moved;
        }, ct);
        return failure ?? ChangeSetOutcome.Done(ChangeSetText.Of("changeSet.undone"));
    }

    /// <summary>A model goes back to its previous version plus the fields the set added, retired, and the types it changed, changed back; without either it is a plain rollback.</summary>
    private async Task<ChangeSetOutcome?> UndoModelAsync(ChangeSetItem item, int defId, long revision, int previous, string actor, string note, CancellationToken ct)
    {
        var before = await definitions.GetVersionAsync(defId, previous, ct);
        var mine = await definitions.GetVersionAsync(defId, item.Version, ct);
        if (!before.Success || !mine.Success) return ChangeSetOutcome.Refused($"{item.Reference}: a version is missing.", $"{item.Reference}: نسخه‌ای پیدا نشد.");
        var merged = RetireNewFields(before.Value!.PayloadJson, mine.Value!.PayloadJson);
        if (merged is null) return Refusal(item, await definitions.RollbackAsync(defId, previous, revision, actor, ct, note));
        var draft = await definitions.CreateDraftAsync(defId, previous, revision, actor, ct);
        if (Refusal(item, draft) is { } notOpened) return notOpened;
        var saved = await definitions.SaveDraftAsync(defId, merged, note, draft.Value!.Info.Revision, actor, ct);
        if (Refusal(item, saved) is { } notSaved) return notSaved;
        return Refusal(item, await definitions.PublishAsync(defId, saved.Value!.Info.Revision, actor, ct));
    }

    /// <summary>
    /// The payload of the previous model with the fields <paramref name="setJson"/> added appended as retired fields (not required, so a hidden field never blocks a save) and the types it changed as
    /// changes back (<see cref="FieldChange.Undo"/>); null when the set did neither. Pure.
    /// </summary>
    public static string? RetireNewFields(string beforeJson, string setJson)
    {
        JsonObject? before, mine;
        try { before = JsonNode.Parse(beforeJson) as JsonObject; mine = JsonNode.Parse(setJson) as JsonObject; }
        catch (JsonException) { return null; }
        if (before is null || mine is null) return null;
        var had = Slug.SlugsIn(before["fields"]).ToHashSet(StringComparer.Ordinal);
        var added = (mine["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => KindChecks.Str(f["slug"]) is { } s && !had.Contains(s)).ToList();
        if (!FieldChange.Undo(before, mine) && added.Count == 0) return null;
        if (before["fields"] is not JsonArray fields) { fields = new JsonArray(); before["fields"] = fields; }
        foreach (var field in added)
        {
            var copy = (JsonObject)field.DeepClone();
            copy.Remove("required");
            copy["retired"] = true;
            fields.Add(copy);
        }
        return before.ToJsonString();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Runs <paramref name="body"/> in one database transaction (inside the execution strategy) with the publish scope of the set: a refusal or an exception rolls everything back. Afterwards the
    /// definition caches drop what they read inside it; a schema change that was rolled back is written to the ledger as failed. SCRUM-767: what the body says it changed is told once to what
    /// follows a publish (<see cref="IDefinitionsChanged"/>), after the commit and outside the scope; not when the set failed.
    /// </summary>
    public async Task<ChangeSetOutcome?> InTransactionAsync(int id, string actor, Func<DefinitionPublishScope, List<SchemaResult>, List<ChangedDefinition>, Task<ChangeSetOutcome?>> body,
        CancellationToken ct)
    {
        var rolledBack = new List<SchemaResult>();
        var changed = new List<ChangedDefinition>();
        ChangeSetOutcome? failure = null;
        var joined = db.Database.CurrentTransaction is not null;   // inside a steps action: its transaction is the one, and it rolls back on a refusal
        try
        {
            if (joined)
            {
                using var inner = DefinitionPublishScope.Begin(id);
                failure = await body(inner, rolledBack, changed);
                if (failure is null && changed.Count > 0)   // the action's transaction is still open: what follows opens its own connection, so it cannot run here; the next start installs again (SCRUM-1397)
                {
                    await InstallRecord.ReopenAsync(db, $"change set {id} was published inside a larger action.", ct);
                    log.LogInformation("Change set {Id} is part of a larger action: the next start applies the module data of what it changed.", id);
                }
                return failure;
            }
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                rolledBack.Clear();
                changed.Clear();
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                using var scope = DefinitionPublishScope.Begin(id);
                failure = await body(scope, rolledBack, changed);
                if (failure is null) { await tx.CommitAsync(ct); return; }
                try { await tx.RollbackAsync(ct); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException) { }   // the server rolled it back already
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Change set {Id}: the transaction failed and was rolled back.", id);
            failure = ChangeSetOutcome.Refused($"Nothing was changed: {ex.Message}", $"هیچ چیز تغییر نکرد: {ex.Message}");
        }
        finally
        {
            if (!joined) db.ChangeTracker.Clear();
            cache.Forget();   // SCRUM-767: everything read inside it, also the old keys the containers of the set give
        }
        if (failure is null) await FollowAsync(id, changed, actor);
        if (failure is not null && rolledBack.Count > 0)
        {
            try { await ModelSchemaApplier.WriteFailedAsync(services, rolledBack, actor, id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Change set {Id}: the failed schema changes could not be written to the ledger.", id); }
        }
        if (failure is not null) log.LogWarning("Change set {Id} was not changed: {Reason}", id, failure.Message.En);
        return failure;
    }

    /// <summary>Tells what follows a publish; the set is published whatever happens here, so a request that ended does not stop it and a problem is only logged.</summary>
    private async Task FollowAsync(int id, IReadOnlyList<ChangedDefinition> changed, string actor)
    {
        if (changed.Count == 0) return;
        foreach (var hook in services.GetServices<IDefinitionsChanged>())
        {
            try { await hook.ChangedAsync(changed, actor, CancellationToken.None); }
            catch (Exception ex)
            {
                log.LogError(ex, "Change set {Id}: what follows its publish failed; the next start applies it.", id);
                await InstallRecord.ReopenAsync(db, $"change set {id} was published: {ex.GetBaseException().Message}", CancellationToken.None);
            }
        }
    }

    private static ChangeSetOutcome? Refusal<T>(ChangeSetItem item, DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return null;
        var first = outcome.Errors?.FirstOrDefault();
        var reason = first is null ? outcome.Code ?? "refused" : $"{first.Pointer} {first.Message}".Trim();
        var fa = first?.MessageFa is { } told ? $"{first.Pointer} {told}".Trim() : reason;
        return ChangeSetOutcome.Refused($"{item.Reference}: {reason}; nothing was changed.", $"{item.Reference}: {fa}؛ چیزی تغییر نکرد.");
    }

    private static ChangeSetOutcome? ScopeRefusal(DefinitionPublishScope scope)
        => scope.Problems.Count == 0 ? null : ChangeSetOutcome.Refused($"{scope.Problems[0]}; nothing was changed.", $"{scope.Problems[0]}؛ چیزی تغییر نکرد.");

    private static ChangeSetOutcome BlockedBy(ChangeSetCheck check)
    {
        var blocked = check.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).ToList();
        var first = blocked[0];
        return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.blocked", blocked.Count, first.Item, first.Message.Text));
    }
}
