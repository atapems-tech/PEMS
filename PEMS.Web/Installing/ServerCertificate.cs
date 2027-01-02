using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PEMS.Web.Installing;

/// <summary>The certificate of the web server as one file with its key. A made one is made on the server it is for; its key never leaves it.</summary>
public static class ServerCertificate
{
    public const string PathSetting = "Kestrel:Certificates:Default:Path";
    public const string PasswordSetting = "Kestrel:Certificates:Default:Password";

    private const int Years = 5;

    /// <summary>A certificate for the address, this machine and localhost. A browser trusts it after its public part was installed on the computer.</summary>
    public static (byte[] File, byte[] Public) Make(string host, string password)
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest(new X500DistinguishedName($"CN={host}"), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        foreach (var name in new[] { host, Environment.MachineName, "localhost" }.Distinct(StringComparer.OrdinalIgnoreCase))
            if (IPAddress.TryParse(name, out var address)) names.AddIpAddress(address);
            else names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));   // a web server
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(Years));
        return (made.Export(X509ContentType.Pfx, password), made.Export(X509ContentType.Cert));
    }

    /// <summary>Throws when the password does not open the file or the file has no key.</summary>
    public static byte[] Read(string file, string? password)
    {
        var bytes = File.ReadAllBytes(file);
        using var own = X509CertificateLoader.LoadPkcs12(bytes, password, X509KeyStorageFlags.EphemeralKeySet);
        return own.HasPrivateKey ? bytes : throw new CryptographicException("The file holds no private key; export the certificate with its key (.pfx).");
    }
}
