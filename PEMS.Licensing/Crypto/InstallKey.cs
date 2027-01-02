using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using PEMS.Licensing.Formats;

namespace PEMS.Licensing.Crypto;

/// <summary>The install key pair (ECDSA P-256, ES256). The private half is held by the platform where it can be non-exportable.</summary>
public interface IInstallSigner : IDisposable
{
    /// <summary>SubjectPublicKeyInfo, base64url.</summary>
    string PublicKey { get; }
    /// <summary><c>tpm</c>, <c>cng-machine</c> or <c>software</c> (design 4.3): what really protects the key.</summary>
    string KeyProtection { get; }
    byte[] Sign(byte[] message);
}

public interface IInstallKeyStore
{
    IInstallSigner? Load();
    /// <summary>The key of this installation: a new one only when there is none, so no key is ever written over.</summary>
    IInstallSigner Create();
}

public static class InstallKeyVerifier
{
    public static bool Verify(string publicKeySpkiBase64Url, byte[] message, byte[] signature)
    {
        if (!Base64Url.TryDecode(publicKeySpkiBase64Url, out var spki)) return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            return ecdsa.VerifyData(message, signature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return false; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Signs one file of a program that is not installed, so a change on the way is seen; nothing of it is kept.</summary>
    public static IInstallSigner ForOneFile() => new EcdsaSigner(ECDsa.Create(ECCurve.NamedCurves.nistP256), "none");

    public static string PublicKeyHash(string publicKeySpkiBase64Url)
        => Base64Url.Encode(SHA256.HashData(Base64Url.Decode(publicKeySpkiBase64Url)));
}

/// <summary>Software key kept in a file of the seal directory (mode 0600 on Unix). Casual-copy protection only; used on Linux and Docker without a
/// TPM.</summary>
public sealed class FileInstallKeyStore : IInstallKeyStore
{
    private readonly string _path;

    public FileInstallKeyStore(string sealDirectory) => _path = Path.Combine(sealDirectory, "install.key");

    public IInstallSigner? Load()
    {
        if (!File.Exists(_path)) return null;
        var ecdsa = ECDsa.Create();
        ecdsa.ImportPkcs8PrivateKey(File.ReadAllBytes(_path), out _);
        return new EcdsaSigner(ecdsa, "software");
    }

    public IInstallSigner Create()
    {
        if (Load() is { } known) return known;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllBytes(_path, ecdsa.ExportPkcs8PrivateKey());
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return new EcdsaSigner(ecdsa, "software");
    }
}

/// <summary>Windows machine-scope CNG key with the non-exportable flag. It stops ordinary export tools; it does not bind to hardware without a TPM (design
/// 4.3). Each installation of a machine has its own, by its name.</summary>
public sealed class CngInstallKeyStore(string instance) : IInstallKeyStore
{
    private const string First = "PEMS-Install-Key";

    public string KeyName => instance == LicensingSettings.DefaultInstance ? First : $"{First}-{instance}";

    public IInstallSigner? Load()
    {
        if (!OperatingSystem.IsWindows() || !CngKey.Exists(KeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.MachineKey))
            return null;
        return new EcdsaSigner(new ECDsaCng(CngKey.Open(KeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.MachineKey)),
            "cng-machine");
    }

    public IInstallSigner Create()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (Load() is { } known) return known;
        var parameters = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            KeyCreationOptions = CngKeyCreationOptions.MachineKey,
            ExportPolicy = CngExportPolicies.None,
        };
        try { return new EcdsaSigner(new ECDsaCng(CngKey.Create(CngAlgorithm.ECDsaP256, KeyName, parameters)), "cng-machine"); }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"The account {Environment.UserName} could not make the key of this installation ({KeyName}): {ex.Message} "
                + "Windows lets an administrator make it: repair the installation with its installer.", ex);
        }
    }

    /// <summary>The key is there, and the account of the service may sign with it, not change or delete it. Only an administrator may do both, so the installer
    /// does it before the first start.</summary>
    [SupportedOSPlatform("windows")]
    public void LetIn(string account)
    {
        const CngPropertyOptions accessList = (CngPropertyOptions)4;   // DACL_SECURITY_INFORMATION
        Create().Dispose();
        var service = new NTAccount(account).Translate(typeof(SecurityIdentifier));
        var rights = new RawSecurityDescriptor($"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GR;;;{service})");   // Windows, administrators, the service
        var bytes = new byte[rights.BinaryLength];
        rights.GetBinaryForm(bytes, 0);
        using var key = CngKey.Open(KeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.MachineKey);
        key.SetProperty(new CngProperty("Security Descr", bytes, accessList));
    }
}

internal sealed class EcdsaSigner : IInstallSigner
{
    private readonly ECDsa _ecdsa;

    public EcdsaSigner(ECDsa ecdsa, string keyProtection)
    {
        _ecdsa = ecdsa;
        KeyProtection = keyProtection;
        PublicKey = Base64Url.Encode(ecdsa.ExportSubjectPublicKeyInfo());
    }

    public string PublicKey { get; }
    public string KeyProtection { get; }
    public byte[] Sign(byte[] message) => _ecdsa.SignData(message, HashAlgorithmName.SHA256);
    public void Dispose() => _ecdsa.Dispose();
}
