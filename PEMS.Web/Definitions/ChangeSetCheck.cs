using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A text of the change sets in both languages.</summary>
public sealed record ChangeSetText(string En, string Fa)
{
    public TranslatableText Text => Msg(En, Fa);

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

/// <summary>The check of a change set (see the note at the top of ChangeSets.cs): validation, impact, preview and the planned SQL.</summary>
public sealed partial class ChangeSetService
{
    /// <summary>How many users and addresses of one draft the check page lists.</summary>
    private const int Listed = 20;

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
                findings.Add(change.Refusal is { } refusal
                    ? new(ChangeSetSections.Sql, change.Target, ChangeSetSeverities.Blocked, Told(refusal))   // SCRUM-1418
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
            if (await DraftOfAsync(ids, d, ct) is not { } open)
            {
                findings.Add(new(ChangeSetSections.Validation, NameOf(d), ChangeSetSeverities.Blocked, ChangeSetText.Of("changeSet.noDraft")));
                continue;
            }
            var draft = new CheckedDraft(d, open.Id, open.Version, findings);
            await ValidateAsync(draft, ids.Values, members, ct);
            var flat = DefinitionSections.FlatOf(d.Kind, d.Key, open.Version.PayloadJson);   // SCRUM-767: the container's own old document; null when it only holds others
            var changed = await ChangedAsync(d, open.Id, open.Version.PayloadJson, ct);
            await ImpactAsync(draft, flat, changed, together, members, ct);

            // 3. preview: the draft rendered with every draft of the set (SCRUM-1269), and its address once published
            draft.Tell(ChangeSetSections.Preview, ChangeSetSeverities.Info, new("See the draft as it will look, with sample rows.", "پیش‌نویس را همان‌گونه که خواهد شد، با ردیف‌های نمونه ببینید."),
                DefinitionEditorLinks.Preview(d.Reference, set));
            foreach (var address in Addresses(d, flat is not null, changed).Take(Listed))
                draft.Tell(ChangeSetSections.Preview, ChangeSetSeverities.Info, new($"Its address once published: {address}", $"نشانی آن پس از انتشار: {address}"), address);

            // the schema reads a module or a model as its own old document: a container that has none (headed by a record type or a page, or a module without settings) plans nothing, as its rows did
            if (flat is null) continue;
            if (d.Kind is SlugKinds.Module or SlugKinds.Model) modules.Add(d.Module);
            if (d.Kind == SlugKinds.Model) draftModels.Add(new PublishedDefinition(d.Kind, d.Key, "core", d.Version, flat, open.Version.Info.ContentHash));
        }
        return new DraftsCheck(findings, modules, draftModels);
    }

    /// <summary>One draft while it is checked: its row, its open version, and where its findings go.</summary>
    private sealed record CheckedDraft(ChangeSetItem Item, int Id, DefinitionVersionPayload Version, List<ChangeSetFinding> Findings)
    {
        public void Tell(string section, string severity, ChangeSetText message, string? link = null) => Findings.Add(new(section, NameOf(Item), severity, message, link));
    }

    private static string NameOf(ChangeSetItem item) => $"{item.Kind} {item.Key}";

    /// <summary>The definition of <paramref name="item"/> and its open draft; null when either is gone.</summary>
    private async Task<(int Id, DefinitionVersionPayload Version)?> DraftOfAsync(Dictionary<(string Kind, string Key), int> ids, ChangeSetItem item, CancellationToken ct)
        => ids.TryGetValue((item.Kind, item.Key), out var id) && await definitions.GetDraftAsync(id, ct) is { Success: true } draft ? (id, draft.Value!) : null;

    /// <summary>
    /// 1. validation: what the publish itself would refuse (SCRUM-767: the kind's rules, a container's member by member, the platform fields and the keyed checks, SCRUM-1262, for which a model's open
    /// draft counts), and a parent that is neither published nor in the set; a stored container is never served as itself, so it is looked up as a container too.
    /// </summary>
    private async Task ValidateAsync(CheckedDraft draft, IReadOnlyCollection<int> together, HashSet<(string Kind, string Key)> members, CancellationToken ct)
    {
        var answer = await definitions.CheckDraftAsync(draft.Id, together, ct);
        IReadOnlyList<DefinitionFieldError> errors = answer switch
        {
            { Success: true } => [],
            { Errors: { Count: > 0 } told } => told,
            _ => [new DefinitionFieldError("", "refused", "Def_Err_Type", answer.Code ?? "The draft could not be checked.")],
        };
        foreach (var error in errors) draft.Tell(ChangeSetSections.Validation, ChangeSetSeverities.Blocked, Invalid(error));
        foreach (var (kind, key) in Parents(draft.Item))
        {
            if (members.Contains((kind, key)) || await cache.GetPublishedAsync(kind, key, "core", ct) is not null) continue;
            if (!(await cache.SectionsAsync(ct)).IsContainer(kind, key)) draft.Tell(ChangeSetSections.Validation, ChangeSetSeverities.Blocked, ChangeSetText.Of("changeSet.parentMissing", kind, key));
        }
        if (errors.Count == 0) draft.Tell(ChangeSetSections.Validation, ChangeSetSeverities.Ok, new("The draft is valid.", "پیش‌نویس معتبر است."));
    }

    /// <summary>An error of a draft as a finding: with its place, in Persian too when the error has a Persian message.</summary>
    private static ChangeSetText Invalid(DefinitionFieldError error)
    {
        var text = ChangeSetText.Of("changeSet.invalid", error.Pointer, error.Message);
        var fa = error.MessageFa is null ? text.Fa : error.Pointer.Length == 0 ? error.MessageFa : ChangeSetText.Of("changeSet.invalid", error.Pointer, error.MessageFa).Fa;
        return new(text.En.Trim(), fa);
    }

    /// <summary>
    /// 2. impact: the publish precheck (what another draft of the set gives counts as there), a field taken out of a model, and who uses the definition and the members the draft changes.
    /// </summary>
    private async Task ImpactAsync(CheckedDraft draft, string? flat, IReadOnlyList<ChangedDefinition> changed, DraftedDefinitions together, HashSet<(string Kind, string Key)> members, CancellationToken ct)
    {
        var item = draft.Item;
        var report = await impact.PrecheckPublishAsync(draft.Id, together, ct);
        foreach (var found in report.Items.Where(i => i.Severity != "safe" && !InSet(i.Path, members)))
        {
            var severity = found.Severity == "blocked" ? ChangeSetSeverities.Blocked : ChangeSetSeverities.Warning;
            draft.Tell(ChangeSetSections.Impact, severity, new($"{found.Path}: {found.Message}", $"{found.Path}: {found.MessageFa ?? found.Message}"));
        }
        if (flat is not null)
            foreach (var field in await RemovedFieldsAsync(item, flat, ct))
                draft.Tell(ChangeSetSections.Impact, ChangeSetSeverities.Warning, ChangeSetText.Of("changeSet.fieldRemoved", field));

        var users = new List<DefinitionUsage>(await impact.UsedByAsync(item.Kind, item.Key, ct));
        foreach (var member in changed.Where(c => (c.Kind, c.Key) != (item.Kind, item.Key))) users.AddRange(await impact.UsedByAsync(member.Kind, member.Key, ct));
        users = users.Distinct().ToList();
        foreach (var user in users.Take(Listed))
            draft.Tell(ChangeSetSections.Impact, ChangeSetSeverities.Info, new($"Used by {user.Kind} {user.Key} ({user.Role}).", $"به کار رفته در {user.Kind} {user.Key} ({user.Role})."));
        if (users.Count > Listed)
            draft.Tell(ChangeSetSections.Impact, ChangeSetSeverities.Info, new($"And {users.Count - Listed} more users.", $"و {users.Count - Listed} مورد دیگر."));
    }

    /// <summary>SCRUM-767: the definitions the draft changes, adds or removes, by old kind and key, against the published version of its row.</summary>
    private async Task<IReadOnlyList<ChangedDefinition>> ChangedAsync(ChangeSetItem d, int defId, string payload, CancellationToken ct)
        => DefinitionMembers.Changed(d.Kind, d.Key, await PublishedAsync(defId, ct), payload);

    /// <summary>The payload of the published version of a row, or null.</summary>
    private async Task<string?> PublishedAsync(int defId, CancellationToken ct)
    {
        var detail = await definitions.GetAsync(defId, ct);
        if (!detail.Success || detail.Value!.Summary.PublishedVersion is not { } version) return null;
        return await definitions.GetVersionAsync(defId, version, ct) is { Success: true } now ? now.Value!.PayloadJson : null;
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
        static IEnumerable<string> Fields(string json) => Slug.SlugsIn((JsonNode.Parse(json) as JsonObject)?["fields"]);
        try { return Fields(published.PayloadJson).Except(Fields(payload), StringComparer.Ordinal).ToList(); }
        catch (JsonException) { return []; }
    }
}
