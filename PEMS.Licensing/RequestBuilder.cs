using System.Security.Cryptography;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Licensing.Seal;

namespace PEMS.Licensing;

public sealed record BuiltRequest(string FileText, PendingRequest Pending, RequestPayload Payload)
{
    /// <summary>The request as one line to copy.</summary>
    public string Key => SignedFileCodec.ToKey(FileText);
}

/// <summary>Builds and signs a .pemsreq with the install key (design 5.2).</summary>
public static class RequestBuilder
{
    public static BuiltRequest Build(
        string requestType, SealRecord seal, FingerprintInfo fingerprint, IInstallSigner signer, DateTimeOffset now,
        string customerRef, string orderRef, string? previousLicenceId, string? reason, string productVersion, string buildDate)
    {
        if (!RequestTypes.All.Contains(requestType)) throw new ArgumentOutOfRangeException(nameof(requestType));

        var nonce = Base64Url.Encode(RandomNumberGenerator.GetBytes(16));
        var payload = new RequestPayload(
            requestType, nonce, now,
            new ProductInfo("PEMS", productVersion, buildDate),
            new InstallInfo(seal.InstallId, seal.InstallTimeUtc, seal.InstallPub, seal.InstallKeyAlg, seal.KeyProtection),
            fingerprint,
            new SealInfo(seal.Counter, seal.AuditHead, seal.State),
            new CustomerInfo(Trim(customerRef, 64), Trim(orderRef, 64)),
            previousLicenceId ?? seal.LicenceId,
            reason is null ? null : Trim(reason, 500),
            seal.Eula);

        var bytes = LicenseJson.ToBytes(payload);
        var text = SignedFileCodec.Create(FileFormats.Request, bytes, FileFormats.AlgInstall, "inst-" + seal.InstallId, signer.Sign);
        var pending = new PendingRequest(nonce, requestType, now, Evaluation.LicenseVerifier.Hash(bytes), text);
        return new BuiltRequest(text, pending, payload);
    }

    /// <summary>A request that was kept with its text; null when only its number was kept.</summary>
    public static BuiltRequest? Read(PendingRequest pending)
        => SignedFileCodec.Parse(pending.File, FileFormats.Request).Value is { } file && LicenseJson.FromBytes<RequestPayload>(file.PayloadBytes) is { } payload
            ? new BuiltRequest(pending.File!, pending, payload) : null;

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}
