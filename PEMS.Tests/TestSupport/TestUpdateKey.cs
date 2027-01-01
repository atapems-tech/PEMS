extern alias VendorTool;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.TestSupport;

/// <summary>A throw-away update key, made in memory, and the product keys that trust it.</summary>
public sealed class TestUpdateKey : IDisposable
{
    public const string KeyId = "update-test";
    public static readonly UpdateKeys Nobody = new([]);

    public VendorSigner Signer { get; }
    public UpdateKeys Trust { get; }

    public TestUpdateKey()
    {
        var key = new Ed25519PrivateKeyParameters(new SecureRandom());
        Signer = new VendorSigner(KeyId, Base64Url.Encode(key.GeneratePublicKey().GetEncoded()), key.GetEncoded());
        Trust = new UpdateKeys([new TrustedKey(KeyId, Signer.PublicKey)]);
    }

    public byte[] Sign(byte[] package) => ListSigner.SignPackage(package, Signer);

    public void Dispose() => Signer.Dispose();
}
