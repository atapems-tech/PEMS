using PEMS.Application.Definitions;

namespace PEMS.Application.Migration;

// SCRUM-1272 (decision 9 of the redesign, §3.4a): one migrator service builds and reads the packages of definitions. The change-set export, the export of one version, the definition import form,
// the vendor's package panel and the migrator center all use it. The package is the migrator package (MigrationPackage): a zip with manifest.json and definitions/*.json; the older
// pems.definitions/1 JSON file is still read. An import never publishes: the definitions become drafts, and a draft of a module, model, screen or workflow joins the importer's open change set,
// so it goes through the same check and admin publish as an edit made on this site.

/// <summary>A text of the packages in both languages.</summary>
public sealed record PackageText(string En, string Fa);

/// <summary>One definition version to put into a package: <c>appKey:kind:key</c> and the version number (null: the published version).</summary>
public sealed record DefinitionVersionRef(string Reference, int? Version);

/// <summary>The exported items of the requested versions, in the requested order, or what is missing.</summary>
public sealed record DefinitionItems(IReadOnlyList<DefinitionPackageItem> Items, PackageText? Problem)
{
    public bool Ok => Problem is null;
}

/// <summary>A definitions package to download (<see cref="Bytes"/>, <see cref="FileName"/>), or why there is none.</summary>
public sealed record DefinitionPackageDownload(byte[]? Bytes, string FileName, PackageText? Problem, string ContentType = "application/zip")
{
    public bool Ok => Problem is null && Bytes is not null;
}

/// <summary>
/// What a package file holds after it was read and verified: the manifest, its hash and its files for a migrator package (any kind; null and empty for the older JSON file), and its definitions.
/// <see cref="Problem"/> says why the file was refused.
/// </summary>
public sealed record DefinitionPackageFile(PackageManifest? Manifest, string? PackageHash, IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<DefinitionPackageItem> Definitions, PackageText? Problem)
{
    public bool Ok => Problem is null;

    /// <summary>SCRUM-1273: true for a package signed with a trusted key of the vendor (a signature that does not match is refused when the file is read).</summary>
    public bool IsOfVendor => Ok && Manifest is { IsSigned: true };

    public static DefinitionPackageFile Refused(string en, string fa) => new(null, null, new Dictionary<string, byte[]>(), [], new PackageText(en, fa));
}

/// <summary>What an import did: how many definitions were created and how many got a new draft, the change set the drafts joined (null when none did), and the message in both languages.</summary>
public sealed record DefinitionPackageImport(bool Ok, PackageText Message, int Created = 0, int Updated = 0, int? ChangeSet = null);

/// <summary>The one service of definition packages (SCRUM-1272); see the note at the top of the file.</summary>
public interface IDefinitionPackages
{
    /// <summary>The exported items of <paramref name="versions"/>, in that order; the problem names the first version that does not exist or is not published.</summary>
    Task<DefinitionItems> CollectAsync(IReadOnlyList<DefinitionVersionRef> versions, CancellationToken ct = default);

    /// <summary>The definition files of a migrator package: <c>definitions/NNNN-appKey.kind.key.json</c>, one item each, numbered so that they are read back in the given order.</summary>
    IReadOnlyDictionary<string, byte[]> Files(IReadOnlyList<DefinitionPackageItem> items);

    /// <summary>A definitions package of <paramref name="versions"/> (unsigned, every file checksummed), named <paramref name="fileStem"/><c>.pems-definitions.zip</c>.</summary>
    Task<DefinitionPackageDownload> ExportAsync(IReadOnlyList<DefinitionVersionRef> versions, string fileStem, CancellationToken ct = default);

    /// <summary>
    /// Reads and verifies a package file: a migrator package of any kind (signature against <c>Migrator:TrustedKeys</c>, unless it is an unsigned definitions package, and the checksum of every file),
    /// or a <c>pems.definitions/1</c> JSON file. The definitions are the items of its <c>definitions/*.json</c> (or of the JSON file) in order.
    /// </summary>
    DefinitionPackageFile Read(byte[] package);

    /// <summary>
    /// Imports the definitions of <paramref name="package"/> as drafts for <paramref name="actor"/> (kind, key, payload and content hash checked; nothing is published). A draft of a module, model,
    /// screen or workflow joins the actor's open change set. The definitions of a vendor's package stay the product's when they are published (SCRUM-1273).
    /// </summary>
    Task<DefinitionPackageImport> ImportAsync(DefinitionPackageFile package, string actor, CancellationToken ct = default);
}
