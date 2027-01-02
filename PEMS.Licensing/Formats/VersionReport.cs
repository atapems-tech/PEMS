using System.Text.Json;
using PEMS.Licensing.Crypto;

namespace PEMS.Licensing.Formats;

/// <summary>An update as its installation tells it: the checksum of the file, where it led and what came of it. A package of single modules or rows has no
/// <paramref name="From"/>, and the checksum is the one of its list.</summary>
/// <param name="Result"><c>Done</c>, <c>WentBack</c>, <c>Refused</c> or <c>Failed</c>, with the name of the fault; <c>BackNothing</c> and <c>BackLoss</c>: the
/// version before came back hours later, without and with a loss.</param>
public sealed record ReportedUpdate(string Sha256, string? From, string? To, string Result, string? Fault, DateTimeOffset AtUtc);

/// <summary>What runs in an installation and what came of its updates. The client sends it, because the program never calls its maker. It names no person.</summary>
public sealed record VersionReport
{
    public required DateTimeOffset CreatedUtc { get; init; }
    public required string Product { get; init; }

    /// <summary>The modules with their versions.</summary>
    public required IReadOnlyList<ListPart> Modules { get; init; }

    /// <summary>The definitions of the product that were changed there, as <c>kind/key</c>.</summary>
    public IReadOnlyList<string> Changed { get; init; } = [];

    /// <summary>The newest first.</summary>
    public IReadOnlyList<ReportedUpdate> Updates { get; init; } = [];

    /// <summary>The last update, or the installation, with everything that was looked at; null when there was none.</summary>
    public ReportedAttempt? Attempt { get; init; }
    public required string InstallPub { get; init; }
    public string? InstallId { get; init; }
    public string? LicenceId { get; init; }
    public string? LicenceState { get; init; }
}

/// <summary>Writes and reads the file of a report, signed with the key of its installation: a change on the way is seen. Whose key it is says the licence that
/// was made for it.</summary>
public static class VersionReportFile
{
    public const string Extension = ".pemsreport";

    public static string Create(VersionReport report, IInstallSigner signer)
        => SignedFileCodec.Create(FileFormats.Report, LicenseJson.ToBytes(report with { InstallPub = signer.PublicKey }), FileFormats.AlgInstall,
            "inst-" + report.InstallId, signer.Sign);

    public static LicenseResult<VersionReport> Read(string? text)
    {
        var parsed = SignedFileCodec.Parse(text, FileFormats.Report);
        if (!parsed.Ok) return LicenseResult<VersionReport>.Fail(parsed.Failure, parsed.Detail);
        VersionReport? report;
        try { report = LicenseJson.FromBytes<VersionReport>(parsed.Value!.PayloadBytes); }
        catch (JsonException) { report = null; }
        if (report is not { Modules: not null, Changed: not null, Updates: not null, InstallPub: not null } || report.Attempt is not (null or { Checks: not null, Conflicts: not null, Applied: not null }) || !ProductListFile.IsVersion(report.Product))
            return LicenseResult<VersionReport>.Fail(LicenseFailure.BadEncoding, "payload");
        var file = parsed.Value!;
        return file.Envelope.Signature.Alg == FileFormats.AlgInstall && InstallKeyVerifier.Verify(report.InstallPub, file.SignedMessage, file.SignatureBytes)
            ? LicenseResult<VersionReport>.Success(report) : LicenseResult<VersionReport>.Fail(LicenseFailure.BadSignature);
    }
}
