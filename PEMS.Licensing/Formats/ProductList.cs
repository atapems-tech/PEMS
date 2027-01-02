namespace PEMS.Licensing.Formats;

// The content of pems-list.json, form 2 (plan/adr/0018): one form for a version, an installer, an update file, an installed program and a package of rows or
// definitions. ProductListFile reads and writes it.

/// <summary>What a list stands for: a whole version as it was released, or a package that installs, updates, feeds rows or brings definitions.</summary>
public enum PackageKind { Version, Install, Update, Feed, Definitions }

/// <summary>The core versions a part works with; without <see cref="To"/> every later one.</summary>
public sealed record CoreRange(string From, string? To = null);

/// <summary>A part with a version of its own. <see cref="Kind"/> is <c>core</c> or <c>module</c> today; another kind is a new word, not a new form.</summary>
public sealed record ListPart(string Name, string Kind, string Version, CoreRange? Fits = null)
{
    public const string Core = "core", Module = "module";
}

/// <summary>A file below the program folder (or, in a zip, below <c>files/</c>), with <c>/</c> between the folders.</summary>
public sealed record ListFile(string Path, long Size, string Sha256, string? Part = null);

/// <summary>What a user notices, in both languages, and the keys of the issues.</summary>
public sealed record ListChanges(string En, string Fa, IReadOnlyList<string> Issues);

/// <summary>The version an update starts from, with the hash of its list.</summary>
public sealed record ListOrigin(string Product, string? ListSha256 = null);

/// <summary>The rows of one table in a data file of a feed.</summary>
public sealed record PackageDataSet(string Entity, string Mode, string File, int Rows);

public sealed record ProductList
{
    public int Form { get; init; } = ProductListFile.CurrentForm;
    public required PackageKind Kind { get; init; }
    public required string Product { get; init; }
    public string? Tag { get; init; }
    public string? Commit { get; init; }
    public DateOnly? BuildDate { get; init; }

    /// <summary>True for a security repair that every client may install, also one whose updates have ended.</summary>
    public bool? Free { get; init; }
    public IReadOnlyList<ListPart> Parts { get; init; } = [];
    public IReadOnlyList<ListFile> Files { get; init; } = [];

    /// <summary>The names of the migrations of the platform, in their order.</summary>
    public IReadOnlyList<string> Migrations { get; init; } = [];
    public string? OldestOrigin { get; init; }
    public ListChanges? Changes { get; init; }
    public ListOrigin? From { get; init; }

    /// <summary>The definitions a package brings, as <c>kind/key</c>.</summary>
    public IReadOnlyList<string> Definitions { get; init; } = [];
    public IReadOnlyList<PackageDataSet> DataSets { get; init; } = [];

    /// <summary>Of an update file made for one installation: what was chosen for the places the client and the product both changed.</summary>
    public IReadOnlyList<ConflictDecision>? Decisions { get; init; }
}
