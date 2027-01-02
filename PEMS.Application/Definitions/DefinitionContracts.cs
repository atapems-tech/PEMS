using PEMS.Domain.Entities.Definitions;

namespace PEMS.Application.Definitions;

/// <summary>Starting values of the limits in the design document, section 6; settings <c>Definitions:*</c> in env/*.env.</summary>
public sealed class DefinitionLimits
{
    public int MaxPayloadBytes { get; init; } = 1_048_576;
    public int MaxInstancesPerPage { get; init; } = 500;
    public int MaxJsonDepth { get; init; } = 32;
}

/// <param name="MessageFa">the same text in fa, where the check has one; null: the Persian sentence of the code (<see cref="In"/>).</param>
public sealed record DefinitionFieldError(string Pointer, string Code, string MessageKey, string Message, string? MessageFa = null)
{
    /// <summary>The finding as one sentence in the language that is asked.</summary>
    public string In(bool persian) => EngineWords.Finding(persian, Code, Message, MessageFa);

    /// <summary>A property nobody reads stands at <paramref name="pointer"/>.</summary>
    public static DefinitionFieldError Unknown(string pointer, string message) => new(pointer, "unknown-property", "Def_Err_UnknownProperty", message);

    /// <summary>A problem told by an engine text in both languages.</summary>
    public static DefinitionFieldError Told(string pointer, string code, string messageKey, (string En, string Fa) text)
        => new(pointer, code, messageKey, text.En, text.Fa);
}

/// <summary>The check of one part of a definition (a page, a form, a menu, ...) or of its head.</summary>
public interface IDefinitionPart
{
    string Key { get; }
    /// <summary>Checks the payload; an empty list means valid.</summary>
    IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits);
    /// <summary>The definitions and components the payload points to (written to DefinitionReferences).</summary>
    IReadOnlyList<DefinitionRef> References(string payloadJson);
}

public sealed record DefinitionRef(string ToKind, string ToKey, string Role);

public enum DefinitionFailure { None, NotFound, Concurrency, Conflict, Invalid }

public sealed record DefinitionOutcome<T>(T? Value, DefinitionFailure Failure = DefinitionFailure.None, string? Code = null,
    IReadOnlyList<DefinitionFieldError>? Errors = null)
{
    public bool Success => Failure == DefinitionFailure.None;
    public static DefinitionOutcome<T> Ok(T value) => new(value);
    public static DefinitionOutcome<T> Fail(DefinitionFailure f, string code, IReadOnlyList<DefinitionFieldError>? errors = null)
        => new(default, f, code, errors);
    public static DefinitionOutcome<T> NotFound() => Fail(DefinitionFailure.NotFound, "not-found");
    public static DefinitionOutcome<T> Stale() => Fail(DefinitionFailure.Concurrency, "precondition-failed");
    public static DefinitionOutcome<T> Invalid(IReadOnlyList<DefinitionFieldError> errors) => Fail(DefinitionFailure.Invalid, "validation", errors);
}

public sealed record DefinitionVersionInfo(int Number, DefinitionStatus Status, string ContentHash, string? ChangeSummary, int? ClonedFromNumber,
    DateTime CreatedAtUtc, DateTime? ValidatedAtUtc, DateTime? PublishedAtUtc, string? PublishedBy, DateTime? RetiredAtUtc, long Revision,
        string? CreatedBy = null);

public sealed record DefinitionVersionPayload(DefinitionVersionInfo Info, string PayloadJson);

public sealed record DefinitionSummary(int Id, string Kind, string Key, string AppKey, DefinitionOrigin Origin, string TitleJson, string? DescriptionJson,
    int? PublishedVersion, bool HasDraft, bool IsCustomized, long Revision, DateTime CreatedAtUtc);

public sealed record DefinitionDetail(DefinitionSummary Summary, IReadOnlyList<DefinitionVersionInfo> Versions);

/// <param name="AfterId">Only the definitions after this one in the order of the ids, backwards when <paramref name="Sort"/> starts with the id descending.</param>
public sealed record DefinitionListQuery(string? Kind, string? AppKey, string? Q, bool? Published, IReadOnlyList<(string Field, bool Descending)> Sort,
    int Page, int PageSize, int? AfterId = null);

public sealed record DefinitionPageResult(IReadOnlyList<DefinitionSummary> Items, int Total);

public sealed record CreateDefinition(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson,
    string? ChangeSummary);

/// <summary>Export/import package: hash-checked now; the signature of the signed package comes with #23.</summary>
public sealed record DefinitionPackageItem(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson,
    string ContentHash, int VersionNumber);

public sealed record DefinitionPackage(string Format, DateTime ExportedAtUtc, IReadOnlyList<DefinitionPackageItem> Items)
{
    public const string CurrentFormat = "pems.definitions/1";
}

/// <param name="Unchanged">the items this site already serves or has as an open draft; nothing was written for them.</param>
public sealed record DefinitionImportResult(int Created, int Updated, IReadOnlyList<int> DefinitionIds, int Unchanged = 0);

/// <summary>One difference between the customer's published payload and the shipped one: a JSON Pointer, what happened to it, and both values (null where
/// absent).</summary>
public sealed record DefinitionDiffEntry(string Pointer, string Change, string? Published, string? Shipped);

/// <summary>What a product update did to a definition the customer changed: <see cref="UpstreamChanged"/> is true when the shipped version is newer than the
/// one the customer's published version was made from; <c>MadeFromVersion</c> is the shipped version their own changes were made on, also when a product
/// update was merged into them since.</summary>
public sealed record DefinitionUpstream(bool Customized, bool UpstreamChanged, int? ShippedVersion, int? BasedOnShippedVersion, int? PublishedVersion,
    IReadOnlyList<DefinitionDiffEntry> Diff, bool Truncated, int? MadeFromVersion = null);

/// <summary>Write side (designers and integrations through the REST API).</summary>
public interface IDefinitionService
{
    Task<DefinitionPageResult> ListAsync(DefinitionListQuery query, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> GetAsync(int id, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> GetVersionAsync(int id, int versionNumber, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> GetDraftAsync(int id, CancellationToken ct = default);

    Task<DefinitionOutcome<DefinitionDetail>> CreateAsync(CreateDefinition create, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> UpdateEnvelopeAsync(int id, string titleJson, string? descriptionJson, long expectedRevision, string actor,
        CancellationToken ct = default);
    /// <summary>Opens a draft cloned from the published version (or from <paramref name="fromVersion"/>); one open draft per definition.</summary>
    Task<DefinitionOutcome<DefinitionVersionPayload>> CreateDraftAsync(int id, int? fromVersion, long expectedEnvelopeRevision, string actor,
        CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> SaveDraftAsync(int id, string payloadJson, string? changeSummary, long expectedDraftRevision,
        string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionVersionPayload>> ValidateAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> PublishAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);
    /// <summary>The open draft with the findings a publish of it would be refused for (Invalid, each at its place; a container's at its member), or the draft
    /// when there are none. The check of a change set asks it, so it shows what the publish says and nothing else.</summary>
    Task<DefinitionOutcome<DefinitionVersionPayload>> CheckDraftAsync(int id, IReadOnlyCollection<int>? together = null, CancellationToken ct = default);
    /// <param name="changeSummary">The change summary of the new version; default "Rollback to version N" (the smoke check writes "auto-rollback:
    /// reason").</param>
    Task<DefinitionOutcome<DefinitionDetail>> RollbackAsync(int id, int toVersion, long expectedEnvelopeRevision, string actor, CancellationToken ct = default,
        string? changeSummary = null);
    /// <summary>Takes a definition out of publication; its versions and data stay. False when it is not published.</summary>
    Task<bool> UnpublishAsync(int id, CancellationToken ct = default);
    Task<DefinitionOutcome<DefinitionDetail>> DiscardDraftAsync(int id, long expectedDraftRevision, string actor, CancellationToken ct = default);

    /// <summary>The difference between a customised System definition and what the product ships now; NotFound for a definition that is not shipped.</summary>
    Task<DefinitionOutcome<DefinitionUpstream>> GetUpstreamAsync(int id, CancellationToken ct = default);
    /// <summary>The same for a part (<paramref name="held"/>, from <see cref="HolderAsync"/>).</summary>
    Task<DefinitionOutcome<DefinitionUpstream>> GetHeldUpstreamAsync(HeldDefinition held, CancellationToken ct = default)
        => Task.FromResult(DefinitionOutcome<DefinitionUpstream>.NotFound());
    /// <summary>Republishes the shipped payload as a new version (the customer's version stays in the history and can be rolled back to).</summary>
    Task<DefinitionOutcome<DefinitionDetail>> ResetToShippedAsync(int id, long expectedEnvelopeRevision, string actor, CancellationToken ct = default);

    Task<DefinitionOutcome<DefinitionPackage>> ExportAsync(int id, int? version, CancellationToken ct = default);
    /// <summary>The items of a package as drafts; nothing is published.</summary>
    Task<DefinitionOutcome<DefinitionImportResult>> ImportAsync(DefinitionPackage package, string actor, bool shipped = false, CancellationToken ct = default);

    /// <summary>The definition that holds the part (<paramref name="kind"/>, <paramref name="key"/>), or null; the designers edit the part through
    /// it.</summary>
    Task<HeldDefinition?> HolderAsync(string appKey, string kind, string key, CancellationToken ct = default) => Task.FromResult<HeldDefinition?>(null);

    /// <summary>The published definitions of a kind that stand inside another one (the workflows of the models, the screens of the modules).</summary>
    Task<IReadOnlyList<HeldDefinition>> HeldAsync(string appKey, string kind, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<HeldDefinition>>([]);

    async Task<DefinitionSummary?> FindAsync(string appKey, string kind, string key, CancellationToken ct = default)
        => (await ListAsync(new DefinitionListQuery(kind, appKey, key, null, [], 1, 50), ct))
            .Items.FirstOrDefault(d => d.AppKey == appKey && d.Kind == kind && d.Key == key);

    // ---- one part (held, from HolderAsync, never the row itself); the version numbers are the row's

    /// <summary>The versions of the row that changed the part, oldest first, each with the definition's own document and its hash.</summary>
    Task<IReadOnlyList<DefinitionVersionPayload>> GetHeldVersionsAsync(HeldDefinition held, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DefinitionVersionPayload>>([]);

    Task<DefinitionOutcome<DefinitionVersionPayload>> GetHeldVersionAsync(HeldDefinition held, int versionNumber, CancellationToken ct = default)
        => Task.FromResult(DefinitionOutcome<DefinitionVersionPayload>.NotFound());

    /// <summary>Publishes a new version of the row in which only the part is as in <paramref name="toVersion"/> (null: as the product ships
    /// it); everything else of the row stays.</summary>
    Task<DefinitionOutcome<DefinitionDetail>> RollbackHeldAsync(HeldDefinition held, int? toVersion, long expectedEnvelopeRevision, string actor,
        CancellationToken ct = default)
        => Task.FromResult(DefinitionOutcome<DefinitionDetail>.NotFound());
}

/// <param name="TitleJson">The title as TranslatableText JSON ({"fa": "...", "en": "..."}); null when the owner does not carry one.</param>
public sealed record PublishedDefinition(string Kind, string Key, string AppKey, int VersionNumber, string PayloadJson, string ContentHash,
    string? TitleJson = null)
{
    /// <summary>The module the definition belongs to (<see cref="ModuleContents"/>); null when no container holds it.</summary>
    public string? Module { get; init; }

    /// <summary>The key of the model the part stands in; null when a module, flow or screen holds it.</summary>
    public string? Model { get; init; }

    /// <summary>The payload as it is stored, where <see cref="PayloadJson"/> has the parts written out that it takes from other definitions; null when it takes
    /// none.</summary>
    public string? StoredJson { get; init; }
}

/// <summary>Read side for the runtime (page host, renderers): the published version only, cached and refreshed by the per-kind stamp.</summary>
public interface IDefinitionStore
{
    Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default);

    /// <summary>Every published definition of a kind (the route table and the entity registry read whole kinds); stores that cannot list answer
    /// nothing.</summary>
    Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<PublishedDefinition>>([]);

    /// <summary>The modules this store leaves out because they are switched off; null for a store that knows of none. So a reader tells what is switched off
    /// from what does not exist.</summary>
    ModuleSwitch? Switch => null;
}

/// <summary>Where the definition files (the seeds) are and how the installer reads them.</summary>
public sealed class DefinitionFileOptions
{
    /// <summary>The folder with {kind}/{appKey}/{key}.json; empty means "definitions" next to the application.</summary>
    public string? Folder { get; init; }
    /// <summary>True: an invalid file stops the start-up (the default); false: it is skipped and listed in the problems.</summary>
    public bool FailOnInvalid { get; init; } = true;
}

public sealed record DefinitionFileProblem(string File, string Pointer, string Message);

/// <summary>A definition that ships with the product: read from the system package, written into the definition tables as a System definition.</summary>
public sealed record ShippedDefinition(string Kind, string Key, string AppKey, string TitleJson, string? DescriptionJson, string PayloadJson);

/// <summary>What shipping did: new definitions, upgraded ones, ones already current, ones a customer changed (kept as they are), keys a customer created
/// themselves (never touched), what could not be shipped, and the customized ones (<c>Behind</c>) the product's changes do not fit into, with the reason.</summary>
public sealed record DefinitionShipResult(int Created, int Upgraded, int Unchanged, int KeptCustomized, int CustomerOwned, IReadOnlyList<string> Problems,
    IReadOnlyList<string>? KeptMembers = null, IReadOnlyList<string>? Behind = null)
{
    public bool Ok => Problems.Count == 0;
}

/// <summary>Writes the shipped definitions into the tables; idempotent, so a fresh install and every upgrade run the same code.</summary>
public interface IDefinitionShipper
{
    /// <param name="decisions">The choices for what both sides changed, and where what stays open is told; null: the customer's stays.</param>
    Task<DefinitionShipResult> ShipAsync(IReadOnlyList<ShippedDefinition> items, string actor, CancellationToken ct = default, ShipDecisions? decisions = null);

    /// <summary>After the whole <paramref name="package"/> has shipped: what a customer changed in a definition the product moved goes into the definition that
    /// holds it now, as a change of the customer there, and leaves the row it stood in.</summary>
    Task<MovedMembersResult> CarryMovedAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default)
        => Task.FromResult(new MovedMembersResult([], []));

    /// <summary>Puts one definition an installation changed outside the definition tables (<paramref name="from"/> says where, for the messages) into the
    /// container that holds it, by the rule and with the checks of <see cref="CarryMovedAsync"/>.</summary>
    Task<MovedMembersResult> CarryAsync(StoredContainer from, MovedMember member, string actor, CancellationToken ct = default)
        => Task.FromResult(new MovedMembersResult([], []));

    /// <summary>Reads again which definitions the ones a customer changed name, after they were rewritten in place.</summary>
    Task ReadReferencesAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>Archives (Retired, nothing deleted) every definition an earlier version of the product shipped that is not in <paramref name="package"/>, the
    /// whole System package (only the seeder has it), while it is untouched (System, not customized), the product moved a part of it
    /// to another published definition and no definition of the customer uses the rest.</summary>
    Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null)
        => Task.FromResult(0);
}
