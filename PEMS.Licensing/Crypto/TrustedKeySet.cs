using System.Text.Json;
using PEMS.Licensing.Formats;

namespace PEMS.Licensing.Crypto;

/// <summary>One vendor public key the product accepts. <see cref="RetiredAfter"/> ends trust in what is issued after that instant.</summary>
public sealed record TrustedKey(string KeyId, string PublicKey, DateTimeOffset? RetiredAfter = null);

/// <summary>An envelope whose signature one of the trusted keys made.</summary>
public sealed record OpenedFile(ParsedFile File, TrustedKey Key);

/// <summary>An embedded set of vendor public keys (design 5.3). Rotation adds a key through a signed update, never through a setting.</summary>
public sealed class TrustedKeySet
{
    private readonly Dictionary<string, TrustedKey> _keys;

    public TrustedKeySet(IEnumerable<TrustedKey> keys)
        => _keys = keys.ToDictionary(k => k.KeyId, StringComparer.Ordinal);

    public IReadOnlyCollection<TrustedKey> Keys => _keys.Values;

    /// <summary>Reads an envelope of one format and checks its signature with the key it names.</summary>
    public LicenseResult<OpenedFile> Open(string? text, string format)
    {
        var parsed = SignedFileCodec.Parse(text, format);
        if (!parsed.Ok) return LicenseResult<OpenedFile>.Fail(parsed.Failure, parsed.Detail);
        var file = parsed.Value!;
        var signature = file.Envelope.Signature;
        if (signature.Alg != FileFormats.AlgVendor) return LicenseResult<OpenedFile>.Fail(LicenseFailure.UnknownAlgorithm, signature.Alg);
        if (signature.KeyId is null || !_keys.TryGetValue(signature.KeyId, out var key))
            return LicenseResult<OpenedFile>.Fail(LicenseFailure.UnknownKey, signature.KeyId);
        return Base64Url.TryDecode(key.PublicKey, out var publicKey) && Ed25519.Verify(publicKey, file.SignedMessage, file.SignatureBytes)
            ? LicenseResult<OpenedFile>.Success(new OpenedFile(file, key))
            : LicenseResult<OpenedFile>.Fail(LicenseFailure.BadSignature);
    }

    /// <summary>The public signing keys of the supplier compiled into this assembly (empty until the owner makes the first one).</summary>
    public static TrustedKeySet LoadEmbedded() => new(EmbeddedKeys("trusted-keys.json"));

    /// <summary>The keys this program accepts a licence, a version, an update or a package of: <see cref="LoadEmbedded"/>, and in a development build also the
    /// developer's own, whose name begins with <c>dev-</c> (docs/guidelines/05). What a signature is for says its prefix (<see cref="FileFormats"/>), so a
    /// file of one kind never stands in for another.</summary>
    public static TrustedKeySet OfThisBuild { get; } = new(LoadEmbedded().Keys.Concat(OfDeveloper()));

    /// <summary>What the name of a developer's own key begins with.</summary>
    public const string Developer = "dev-";
#if DEVELOPMENT_KEY
    public const string DeveloperFile = "development-keys.json";
#endif

    private static IEnumerable<TrustedKey> OfDeveloper()
    {
#if DEVELOPMENT_KEY
        if (typeof(TrustedKeySet).Assembly.GetManifestResourceInfo("PEMS.Licensing." + DeveloperFile) is not null)
            return EmbeddedKeys(DeveloperFile).Where(k => k.KeyId.StartsWith(Developer, StringComparison.Ordinal));
#endif
        return [];
    }

    private static IReadOnlyList<TrustedKey> EmbeddedKeys(string name)
    {
        using var stream = typeof(TrustedKeySet).Assembly.GetManifestResourceStream("PEMS.Licensing." + name)
            ?? throw new InvalidOperationException($"Embedded {name} is missing.");
        return JsonSerializer.Deserialize<TrustedKeyFile>(stream, LicenseJson.Options)?.Keys ?? [];
    }

    private sealed record TrustedKeyFile(List<TrustedKey> Keys);
}
