namespace PEMS.Application.Interfaces;

/// <summary>A refusal (<c>Success</c> false, <c>Error</c> the reason) or the signed package to download.</summary>
public sealed class PackageFileResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public byte[]? Bytes { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/zip";
}

/// <summary>The vendor's package panel as operations: build and sign an install, update, feed or definitions-only package and download it. Signing needs the
/// vendor key, which is configuration of the vendor's own deployment only (<c>Migrator:SigningKey</c>, a PKCS#8 private key in base64, and
/// <c>Migrator:SignerKeyId</c>, set in the secrets env file of that machine, never in the repository and never on a customer's installation).</summary>
public interface IPackageBuilder
{
    /// <summary>A feed package: <paramref name="rowsJson"/> is a JSON array of objects (field name to text) for <paramref name="entity"/>, applied in
    /// <paramref name="mode"/> (append, overwrite or merge).</summary>
    [PEMS.Application.Common.PemsOperation("Packager", "BuildFeed", Roles = "SystemAdmin")]
    Task<PackageFileResult> BuildFeedAsync(string toVersion, string entity, string mode, string rowsJson, string? keyFields = null);

    /// <summary>What the feed package would contain (entity, mode, key fields, row count, the first rows, what is refused) without signing or handing out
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
