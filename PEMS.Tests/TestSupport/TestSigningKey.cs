extern alias VendorTool;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.TestSupport;

/// <summary>A throw-away signing key of the supplier, made in memory, and the product keys that trust it.</summary>
public sealed class TestSigningKey : IDisposable
{
    public const string KeyId = "vendor-test";
    public static readonly TrustedKeySet Nobody = new([]);

    public VendorSigner Signer { get; }
    public TrustedKeySet Trust { get; }

    public TestSigningKey()
    {
        var key = new Ed25519PrivateKeyParameters(new SecureRandom());
        Signer = new VendorSigner(KeyId, Base64Url.Encode(key.GeneratePublicKey().GetEncoded()), key.GetEncoded());
        Trust = new TrustedKeySet([new TrustedKey(KeyId, Signer.PublicKey)]);
    }

    public byte[] Sign(byte[] package) => ListSigner.SignPackage(package, Signer);

    public void Dispose() => Signer.Dispose();
}
