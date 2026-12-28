namespace PEMS.Application.Definitions;

// The change set is the one unit of publishing.

/// <summary>The statuses of a change set (the choices of the model <c>admin.change-set</c>).</summary>
public static class ChangeSetStatus
{
    public const string Open = "open", Ready = "ready", Published = "published", Undone = "undone";

    public static readonly IReadOnlyList<string> All = [Open, Ready, Published, Undone];
}

/// <summary>The statuses of a definition version in a change set (<c>[admin].[definition-version]</c>): a draft, the published version, a version a later one
/// replaced.</summary>
public static class ChangeSetItemStatus
{
    public const string Draft = "draft", Published = "published", Retired = "retired";

    public static readonly IReadOnlyList<string> All = [Draft, Published, Retired];
}

/// <summary>A draft of a definition was created, saved or discarded (<see cref="Discarded"/>): what the change set tracker needs to link it to a set.</summary>
public sealed record DefinitionDraft(string Kind, string Key, string AppKey, int Version, string PayloadJson, string ContentHash, string? Summary, string Actor,
    bool Discarded = false);

/// <summary>What follows a draft of one definition, after it is saved: the change set tracker puts a draft of the four kinds into the open change set of its
/// author (a new one when the author has none).</summary>
public interface IDefinitionDrafted
{
    Task DraftedAsync(DefinitionDraft draft, CancellationToken ct = default);
}

/// <summary>What publishing one definition through its change set did: <see cref="Ok"/>, the message in English and Persian, and the change set.</summary>
public sealed record DefinitionSetPublish(bool Ok, string En, string Fa, int? ChangeSet = null);

/// <summary>The change set is the one unit of publishing, so a module, model, screen or workflow published on its own (the definition workbench, the REST API)
/// goes through the change set that holds its draft.</summary>
public interface IDefinitionSetPublisher
{
    /// <summary>The outcome, or null when the definition is not published through a change set (not one of the four kinds, another app, no draft, or no change
    /// set tables yet): the caller publishes it as before.</summary>
    Task<DefinitionSetPublish?> PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct = default);
}

/// <summary>The ambient publish of a change set (or its undo). While one runs, the publish hooks report their problems here instead of only logging them, so
/// the whole set fails and its one transaction is rolled back.</summary>
public sealed class DefinitionPublishScope : IDisposable
{
    private static readonly AsyncLocal<DefinitionPublishScope?> Ambient = new();
    private readonly DefinitionPublishScope? _previous;
    private readonly List<string> _problems = [];

    private DefinitionPublishScope(int changeSet, DefinitionPublishScope? previous)
    {
        ChangeSet = changeSet;
        _previous = previous;
    }

    /// <summary>The publish of a change set running on this flow, or null.</summary>
    public static DefinitionPublishScope? Current => Ambient.Value;

    public int ChangeSet { get; }

    /// <summary>The rows whose drafts the set publishes: a definition one of them takes out of its container may come into another one (the order of the
    /// publishes does not matter).</summary>
    public IReadOnlyCollection<int> Drafts { get; set; } = [];

    /// <summary>The set is being undone: every version that comes back was published before, so a definition that moved inside the set may stand in two
    /// containers until the last one is back.</summary>
    public bool Undoing { get; set; }

    /// <summary>What went wrong in a hook; any problem fails the whole set.</summary>
    public IReadOnlyList<string> Problems { get { lock (_problems) return _problems.ToList(); } }

    public static DefinitionPublishScope Begin(int changeSet)
    {
        var scope = new DefinitionPublishScope(changeSet, Ambient.Value);
        Ambient.Value = scope;
        return scope;
    }

    public void Fail(string problem) { lock (_problems) _problems.Add(problem); }

    public void Dispose() => Ambient.Value = _previous;
}
