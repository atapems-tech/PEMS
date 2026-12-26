using PEMS.Domain.Entities.Definitions;

namespace PEMS.Application.Definitions;

/// <summary>Starting values of the limits in the design document, section 6; settings <c>Definitions:*</c> in env/*.env.</summary>
public sealed class DefinitionLimits
{
    public int MaxPayloadBytes { get; init; } = 1_048_576;
    public int MaxInstancesPerPage { get; init; } = 500;
    public int MaxJsonDepth { get; init; } = 32;
}

/// <param name="MessageFa">SCRUM-767: the same text in fa, where the check has one (the workbench and the change sets show it); null: only <paramref name="Message"/>.</param>
public sealed record DefinitionFieldError(string Pointer, string Code, string MessageKey, string Message, string? MessageFa = null);

/// <summary>What a registered kind knows about its payload. A kind that is not registered cannot be stored.</summary>
public interface IDefinitionKind
{
    string Key { get; }
    /// <summary>Checks the payload; an empty list means valid. Pointers are JSON Pointers into the payload.</summary>
    IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits);
    /// <summary>The definitions and components the payload points to (written to DefinitionReferences).</summary>
    IReadOnlyList<DefinitionRef> References(string payloadJson);
    /// <summary>
    /// SCRUM-1236: true when the engine derives the same definition from a convention, so a System row whose file the product no longer ships may be retired (only when nobody customized it).
    /// The default: never.
    /// </summary>
    bool SupersededByConvention(string key, string payloadJson) => false;

    /// <summary>SCRUM-1399: false for a stored document of a shape no engine runs any more: the product's version replaces it, also one a customer changed, and one no longer shipped is retired.</summary>
    bool Runs(string key, string payloadJson) => true;
}

public sealed record DefinitionRef(string ToKind, string ToKey, string Role);

public enum DefinitionFailure { None, NotFound, Concurrency, Conflict, Invalid }

public sealed record DefinitionOutcome<T>(T? Value, DefinitionFailure Failure = DefinitionFailure.None, string? Code = null,
    IReadOnlyList<DefinitionFieldError>? Errors = null)
{
    public bool Success => Failure == DefinitionFailure.None;
    public static DefinitionOutcome<T> Ok(T value) => new(value);
    public static DefinitionOutcome<T> Fail(DefinitionFailure f, string code, IReadOnlyList<DefinitionFieldError>? errors = null) => new(default, f, code, errors);
    public static DefinitionOutcome<T> NotFound() => Fail(DefinitionFailure.NotFound, "not-found");
    public static DefinitionOutcome<T> Stale() => Fail(DefinitionFailure.Concurrency, "precondition-failed");
    public static DefinitionOutcome<T> Invalid(IReadOnlyList<DefinitionFieldError> errors) => Fail(DefinitionFailure.Invalid, "validation", errors);
}

public sealed record DefinitionVersionInfo(int Number, DefinitionStatus Status, string ContentHash, string? ChangeSummary, int? ClonedFromNumber,
    DateTime CreatedAtUtc, DateTime? ValidatedAtUtc, DateTime? PublishedAtUtc, string? PublishedBy, DateTime? RetiredAtUtc, long Revision, string? CreatedBy = null);

public sealed record DefinitionVersionPayload(DefinitionVersionInfo Info, string PayloadJson);

public sealed record DefinitionSummary(int Id, string Kind, string Key, string AppKey, DefinitionOrigin Origin, string TitleJson, string? DescriptionJson,
    int? PublishedVersion, bool HasDraft, bool IsCustomized, long Revision, DateTime CreatedAtUtc);

public sealed record DefinitionDetail(DefinitionSummary Summary, IReadOnlyList<DefinitionVersionInfo> Versions);

public sealed record DefinitionListQuery(string? Kind, string? AppKey, string? Q, bool? Published, IReadOnlyList<(string Field, bool Descending)> Sort, int Page, int PageSize);

public sealed record DefinitionPageResult(IReadOnlyList<DefinitionSummary> Items, int Total);

public sealed record CreateDefinition(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson, string? ChangeSummary);

/// <summary>Export/import package: hash-checked now; the signature of the signed package comes with #23.</summary>
public sealed record DefinitionPackageItem(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson, string ContentHash, int VersionNumber);

public sealed record DefinitionPackage(string Format, DateTime ExportedAtUtc, IReadOnlyList<DefinitionPackageItem> Items)
{
    public const string CurrentFormat = "pems.definitions/1";
}

/// <param name="Unchanged">SCRUM-1273: the items this site already serves or has as an open draft; nothing was written for them.</param>
public sealed record DefinitionImportResult(int Created, int Updated, IReadOnlyList<int> DefinitionIds, int Unchanged = 0);

/// <summary>One difference between the customer's published payload and the shipped one (SCRUM-448): a JSON Pointer, what happened to it, and both values (null where absent).</summary>
public sealed record DefinitionDiffEntry(string Pointer, string Change, string? Published, string? Shipped);

/// <summary>
/// What a product update did to a definition the customer changed (SCRUM-448): <see cref="UpstreamChanged"/> is true when the shipped version is newer than the one the customer's published version
/// was made from; <see cref="Diff"/> lists the differences between the published payload and the current shipped payload (capped; <see cref="Truncated"/> says so).
/// </summary>
public sealed record DefinitionUpstream(bool Customized, bool UpstreamChanged, int? ShippedVersion, int? BasedOnShippedVersion, int? PublishedVersion, IReadOnlyList<DefinitionDiffEntry> Diff, bool Truncated);

/// <summary>Write side (designers and integrations through the REST API). Every method that changes data takes the signed-in user's name.</summary>
public interface IDefinitionService
{
    Task<DefinitionPageResult> ListAsync(DefinitionListQuery query, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> GetAsync(int id, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> GetVersionAsync(int id, int versionNumber, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> GetDraftAsync(int id, CancellationToken ct = default);

    Task<DefinitionOutcome<DefinitionDetail>> CreateAsync(CreateDefinition create, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> UpdateEnvelopeAsync(int id, string titleJson, string? descriptionJson, long expectedRevision, string actor, CancellationToken ct = default);
    /// <summary>Opens a draft cloned from the published version (or from <paramref name="fromVersion"/>); one open draft per definition.</summary>
    Task<DefinitionOutcome<DefinitionVersionPayload>> CreateDraftAsync(int id, int? fromVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> SaveDraftAsync(int id, string payloadJson, string? changeSummary, long expectedDraftRevision, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> ValidateAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> PublishAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);
    /// <summary>
    /// SCRUM-767: the open draft with the findings a publish of it would be refused for (Invalid, each at its place; a container's at its member), or the draft when there are none. Reads only:
    /// the status, the revision and the references of the draft stay. The check of a change set asks it, so it shows what the publish says and nothing else.
    /// </summary>
    /// <param name="together">The rows whose drafts are published with it (the change set): a definition one of them takes out of its container may come into another one.</param>
    Task<DefinitionOutcome<DefinitionVersionPayload>> CheckDraftAsync(int id, IReadOnlyCollection<int>? together = null, CancellationToken ct = default);
    /// <param name="changeSummary">The change summary of the new version; default "Rollback to version N" (the smoke check writes "auto-rollback: reason", SCRUM-788).</param>
    Task<DefinitionOutcome<DefinitionDetail>> RollbackAsync(int id, int toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default, string? changeSummary = null);
    Task<DefinitionOutcome<DefinitionDetail>> DiscardDraftAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);

    /// <summary>SCRUM-448: the difference between a customised System definition and what the product ships now; NotFound for a definition that is not shipped.</summary>
    Task<DefinitionOutcome<DefinitionUpstream>> GetUpstreamAsync(int id, CancellationToken ct = default);
    /// <summary>
    /// SCRUM-1317: the same for an old definition a stored container holds (<paramref name="held"/>, from <see cref="HolderAsync"/>): the difference of that member between the container's
    /// published and shipped versions, its pointers into the old document; the version numbers are the container's. NotFound when the product does not ship the member. The default: NotFound.
    /// </summary>
    Task<DefinitionOutcome<DefinitionUpstream>> GetHeldUpstreamAsync(HeldDefinition held, CancellationToken ct = default) => Task.FromResult(DefinitionOutcome<DefinitionUpstream>.NotFound());
    /// <summary>SCRUM-448: republishes the shipped payload as a new version (the customer's version stays in the history and can be rolled back to). Conflict "not-shipped" for a definition without a shipped version.</summary>
    Task<DefinitionOutcome<DefinitionDetail>> ResetToShippedAsync(int id, long expectedEnvelopeRevision, string actor, CancellationToken ct = default);

    /// <summary>Exports the published version, or <paramref name="version"/> when given.</summary>
    Task<DefinitionOutcome<DefinitionPackage>> ExportAsync(int id, int? version, CancellationToken ct = default);
    /// <summary>
    /// The items of a package as drafts; nothing is published. A draft brings the title and description of its item, and its publish applies them (SCRUM-1223). An item this site already serves or
    /// has as an open draft is counted and left; another open draft of an item refuses the whole package.
    /// </summary>
    /// <param name="shipped">
    /// SCRUM-1273: true for the package of the vendor, its signature verified. Its publish is then a product update: the version becomes the shipped one and the definition the product's. The
    /// ownership preflight comes first, and the draft of a definition the customer changed keeps the customer's parts, as at an update.
    /// </param>
    Task<DefinitionOutcome<DefinitionImportResult>> ImportAsync(DefinitionPackage package, string actor, bool shipped = false, CancellationToken ct = default);

    /// <summary>
    /// SCRUM-1315: the stored container (model, flow, screen or module) that holds the old definition (<paramref name="kind"/>, <paramref name="key"/>), or null when none does; the designers
    /// edit an old key through it. The default (a store without containers): none.
    /// </summary>
    Task<HeldDefinition?> HolderAsync(string appKey, string kind, string key, CancellationToken ct = default) => Task.FromResult<HeldDefinition?>(null);

    /// <summary>SCRUM-767: the row of exactly this app, kind and key, or null. The default looks in the first matches of the list.</summary>
    async Task<DefinitionSummary?> FindAsync(string appKey, string kind, string key, CancellationToken ct = default)
        => (await ListAsync(new DefinitionListQuery(kind, appKey, key, null, [], 1, 50), ct)).Items.FirstOrDefault(d => d.AppKey == appKey && d.Kind == kind && d.Key == key);

    // ---- SCRUM-767: one old definition a stored container holds (held, from HolderAsync, never the container's own row); the version numbers are the container's

    /// <summary>
    /// The versions of the container that changed the held definition, oldest first, each with the definition's own document and its hash: a version that changed something else is left out, the one
    /// that brought the document served now is the published one, and an open draft is there when it changes the definition. The default: none.
    /// </summary>
    Task<IReadOnlyList<DefinitionVersionPayload>> GetHeldVersionsAsync(HeldDefinition held, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DefinitionVersionPayload>>([]);

    /// <summary>The held definition's own document in a version of its container. The default: NotFound.</summary>
    Task<DefinitionOutcome<DefinitionVersionPayload>> GetHeldVersionAsync(HeldDefinition held, int versionNumber, CancellationToken ct = default)
        => Task.FromResult(DefinitionOutcome<DefinitionVersionPayload>.NotFound());

    /// <summary>Exports the held definition as an item of its old kind, from the container's published version or <paramref name="version"/>; its import and publish put it back into its container. The default: NotFound.</summary>
    Task<DefinitionOutcome<DefinitionPackage>> ExportHeldAsync(HeldDefinition held, int? version, CancellationToken ct = default) => Task.FromResult(DefinitionOutcome<DefinitionPackage>.NotFound());

    /// <summary>
    /// Publishes a new version of the container in which only the held definition is as in <paramref name="toVersion"/> (null: as the product ships it); every other definition of the container stays.
    /// Refused while the container has an open draft. The default: NotFound.
    /// </summary>
    Task<DefinitionOutcome<DefinitionDetail>> RollbackHeldAsync(HeldDefinition held, int? toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default)
        => Task.FromResult(DefinitionOutcome<DefinitionDetail>.NotFound());
}

/// <param name="TitleJson">The title as TranslatableText JSON ({"fa": "...", "en": "..."}); null when the owner does not carry one.</param>
public sealed record PublishedDefinition(string Kind, string Key, string AppKey, int VersionNumber, string PayloadJson, string ContentHash, string? TitleJson = null)
{
    /// <summary>SCRUM-1417: the module the definition belongs to (<see cref="ModuleContents"/>); null when no container holds it.</summary>
    public string? Module { get; init; }
}

/// <summary>Read side for the runtime (page host, renderers): the published version only, cached and refreshed by the per-kind stamp.</summary>
public interface IDefinitionStore
{
    Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default);

    /// <summary>Every published definition of a kind (the route table and the entity registry read whole kinds); stores that cannot list answer nothing.</summary>
    Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<PublishedDefinition>>([]);
}

/// <summary>Where the definition files live and how they are read (SCRUM-572; settings Definitions:Files:* in env/*.env).</summary>
public sealed class DefinitionFileOptions
{
    /// <summary>The folder with {kind}/{appKey}/{key}.json; empty means "definitions" next to the application.</summary>
    public string? Folder { get; init; }
    /// <summary>True: an invalid file stops the start-up (the default); false: it is skipped and listed in the problems.</summary>
    public bool FailOnInvalid { get; init; } = true;
    /// <summary>Watch the folder and reload on change (hot reload).</summary>
    public bool Watch { get; init; } = true;
}

public sealed record DefinitionFileProblem(string File, string Pointer, string Message);

/// <summary>A definition that ships with the product (SCRUM-579): read from the system package, written into the definition tables as a System definition.</summary>
public sealed record ShippedDefinition(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson);

/// <summary>What shipping did: new definitions, upgraded ones, ones already current, ones a customer changed (kept as they are), keys a customer created themselves (never touched), and what could not be shipped.</summary>
/// <param name="KeptMembers">SCRUM-1316: the members of customized containers that stayed the customer's while the rest of the container was upgraded ("container kind key: old kind key").</param>
public sealed record DefinitionShipResult(int Created, int Upgraded, int Unchanged, int KeptCustomized, int CustomerOwned, IReadOnlyList<string> Problems, int PlatformFieldsMerged = 0, IReadOnlyList<string>? KeptMembers = null)
{
    public bool Ok => Problems.Count == 0;
}

/// <summary>Writes the shipped definitions into the tables (ADR-0010 system origin, ADR-0014 cutover); idempotent, so a fresh install and every upgrade run the same code.</summary>
public interface IDefinitionShipper
{
    Task<DefinitionShipResult> ShipAsync(IReadOnlyList<ShippedDefinition> items, string actor, CancellationToken ct = default);

    /// <summary>
    /// SCRUM-1217 (guideline 10 section 0.4a): converts every stored definition version still written in the old one-list form (a rendered
    /// component's <c>options</c>) to <c>settings</c> and <c>inputs</c>; the seeder runs it at every start and the migrator after a package, so
    /// customised and customer definitions follow. Idempotent; returns how many versions changed.
    /// </summary>
    Task<int> UpgradeStoredAsync(CancellationToken ct = default);

    /// <summary>
    /// SCRUM-1236: after the whole System package has shipped, retires the published version of every System definition that is not in <paramref name="package"/>, that nobody customized, and that
    /// its kind derives from a convention (<see cref="IDefinitionKind.SupersededByConvention"/>). A customized row stays published (it still wins over the convention); a customer's row is never
    /// touched. Only for the full package (the seeder): a partial package (a feed) does not say what the product no longer ships. Returns how many were retired. SCRUM-1270: also the old definitions
    /// (record types, pages, forms, actions, data sources, reference data keyed <c>m-...</c>) of a module whose models the package ships, customized ones included (the module's models, screens and
    /// routes now serve them; the customized version stays as a retired version, and its key is added to <paramref name="retiredCustomized"/> so the seeder can say so).
    /// </summary>
    Task<int> RetireSupersededAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default, ICollection<string>? retiredCustomized = null) => Task.FromResult(0);

    /// <summary>
    /// SCRUM-1397: after the whole <paramref name="package"/> has shipped, puts what a customer changed in a definition into the container that holds it now, when the product moved it, as a change
    /// of the customer there, and takes it out of the row it stood in; a row that holds nothing else is archived. Nothing is deleted. A second run finds nothing.
    /// </summary>
    Task<MovedMembersResult> CarryMovedAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default) => Task.FromResult(new MovedMembersResult([], []));

    /// <summary>
    /// SCRUM-1399: puts one definition an installation changed outside the definition tables (<paramref name="from"/> says where, for the messages) into the container that holds it, by the rule and
    /// with the checks of <see cref="CarryMovedAsync"/>.
    /// </summary>
    Task<MovedMembersResult> CarryAsync(StoredContainer from, MovedMember member, string actor, CancellationToken ct = default) => Task.FromResult(new MovedMembersResult([], []));

    /// <summary>
    /// SCRUM-1315: after the four kinds shipped as containers, archives every published old row a stored container now holds (Retired, no longer served; the row, its history and its grants
    /// stay, nothing is deleted). Idempotent. A customized or customer row archived this way is added to <paramref name="archivedCustomized"/>. Returns how many were archived.
    /// </summary>
    Task<int> ArchiveHeldAsync(string actor, CancellationToken ct = default, ICollection<string>? archivedCustomized = null) => Task.FromResult(0);

    /// <summary>
    /// SCRUM-1318 follow-up: archives (Retired, nothing deleted) every container an earlier version of the product shipped that is not in <paramref name="package"/>, the container rows of the
    /// whole System package (only the seeder has it), while it is untouched (System, not customized) and serves nothing any more, as other published containers hold all its definitions.
    /// Idempotent. A container no longer shipped that does not pass is added to <paramref name="kept"/>. Returns how many were archived.
    /// </summary>
    Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null) => Task.FromResult(0);

    /// <summary>
    /// SCRUM-1250 (the generic "replaces" rule): a screen of <paramref name="package"/> may declare in its head <c>replaces</c> the old screens it took over (<see cref="DefinitionSections.Replaced"/>). Each
    /// published row of those, the old screen container and its page, is archived (Retired, nothing is deleted), whoever owns it and even when it still serves a definition no other container holds
    /// (what makes a retired screen answer 500 on a converted database: its actions and sources are gone). The old address then falls to the route table, which sends it on. A row the package ships
    /// itself is never archived. A customized or customer row archived is added to <paramref name="archivedCustomized"/>. Idempotent; returns how many were archived.
    /// </summary>
    Task<int> ArchiveReplacedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? archivedCustomized = null) => Task.FromResult(0);
}

/// <summary>One reason a product update cannot be applied to a customised form (SCRUM-515, 797): the form, the field, the code and the readable reason.</summary>
public sealed record OwnershipProblem(string Kind, string AppKey, string Key, string Field, string Code, string Message)
{
    /// <summary>The line the shipping result and the logs use.</summary>
    public string Line => $"{Kind}/{AppKey}/{Key}: field '{Field}' ({Code}) {Message}";
}

/// <summary>The ownership preflight of an update without writing anything: which customised forms the shipped package would collide with (SCRUM-797).</summary>
public interface IDefinitionPreflight
{
    Task<IReadOnlyList<OwnershipProblem>> CheckOwnershipAsync(IReadOnlyList<ShippedDefinition> items, CancellationToken ct = default);
}

/// <summary>The definitions that ship as JSON files in the data layer (ADR-0014): read once, validated, reloaded when a file changes.</summary>
public interface IDefinitionFiles
{
    IReadOnlyList<PublishedDefinition> All { get; }
    /// <summary>What is wrong with the files of the last load (empty when all are valid).</summary>
    IReadOnlyList<DefinitionFileProblem> Problems { get; }
    /// <summary>A number that grows with every reload (caches compare it).</summary>
    long Generation { get; }
    event Action? Reloaded;
    /// <summary>Reads the folder again now (the watcher calls it after a short pause).</summary>
    void Reload();
}
