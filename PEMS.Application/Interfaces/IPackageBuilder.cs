namespace PEMS.Application.Interfaces;

/// <summary>A refusal (<c>Success</c> false, <c>Error</c> the reason) or the package to download, not signed yet.</summary>
public sealed class PackageFileResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public byte[]? Bytes { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/zip";
}

/// <summary>The vendor's package panel as operations: build an install, update, feed or definitions-only package and download it. The program has no signing
/// key: the vendor tool signs the downloaded file (<c>sign</c>), and no installation runs it before that.</summary>
public interface IPackageBuilder
{
    /// <summary>A feed package: <paramref name="rowsJson"/> is a JSON array of objects (field name to text) for <paramref name="entity"/>, applied in
    /// <paramref name="mode"/> (append, overwrite or merge).</summary>
    [PEMS.Application.Common.PemsOperation("Packager", "BuildFeed", Roles = "SystemAdmin")]
    Task<PackageFileResult> BuildFeedAsync(string toVersion, string entity, string mode, string rowsJson, string? keyFields = null);

    /// <summary>What the feed package would contain (entity, mode, key fields, row count, the first rows, what is refused) without handing out
    /// anything: the preview before download.</summary>
    [PEMS.Application.Common.PemsOperation("Packager", "PreviewFeed", Roles = "SystemAdmin")]
    Task<MigratorResult> PreviewFeedAsync(string toVersion, string entity, string mode, string rowsJson, string? keyFields = null);

    /// <summary>A feed package with only the definitions listed in <paramref name="definitionRefs"/> (appKey:kind:key, one per line or comma separated), each
    /// in its published version. It names no version to come from and changes no schema, so it can be sent to any installed site and run again.</summary>
    [PEMS.Application.Common.PemsOperation("Packager", "BuildDefinitions", Roles = "SystemAdmin")]
    Task<PackageFileResult> BuildDefinitionsAsync(string definitionRefs);

    /// <summary>A first-installation package: the definitions listed in <paramref name="definitionRefs"/> (appKey:kind:key, comma separated) and the schema
    /// level.</summary>
    [PEMS.Application.Common.PemsOperation("Packager", "BuildInstall", Roles = "SystemAdmin")]
    Task<PackageFileResult> BuildInstallAsync(string toVersion, string schemaLevel, string? definitionRefs);

    [PEMS.Application.Common.PemsOperation("Packager", "BuildUpdate", Roles = "SystemAdmin")]
    Task<PackageFileResult> BuildUpdateAsync(string fromVersion, string toVersion, string schemaLevel, string? definitionRefs);
}
