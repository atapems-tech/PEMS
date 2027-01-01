using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PEMS.Application.Checks;
using PEMS.Web.Security;

namespace PEMS.Web.Checks;

/// <summary>The way to the program: its port, its certificate, the address people open, and the proxy before it.</summary>
public sealed class NetworkChecks : IServerCheckGroup
{
    private const string Certificate = "Kestrel:Certificates:Default";
    private const int WarnDays = 30;

    public string Group => "network";

    public async Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct)
    {
        var settings = input.Settings;
        var ports = input.Listening?.Select(a => ServerCheck.Good(Group, "port.own", a)) ?? Addresses(settings).Select(Port);
        return [.. ports, Certified(settings, DateTime.Now), await AddressAsync(settings["Fido2:Origins:0"], ct), Proxy(settings[TrustedProxies.Setting])];
    }

    /// <summary>Where the web server listens: its endpoints, else the setting urls, else what the web server takes by itself.</summary>
    public static IReadOnlyList<string> Addresses(IConfiguration settings)
    {
        var endpoints = settings.GetSection("Kestrel:Endpoints").GetChildren().Select(e => e["Url"]).OfType<string>().ToList();
        return endpoints.Count > 0 ? endpoints
            : (settings["urls"] is { Length: > 0 } urls ? urls : "http://localhost:5000").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public ServerCheck Port(string address)
    {
        int port;
        try { port = BindingAddress.Parse(address).Port; }
        catch (FormatException) { return ServerCheck.Stop(Group, "port.address", address); }
        try
        {
            using var listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            listener.Start();
            return ServerCheck.Good(Group, "port", port);
        }
        catch (SocketException ex) { return ServerCheck.Stop(Group, "port", port, ex.Message); }
    }

    private ServerCheck Certified(IConfiguration settings, DateTime now)
    {
        if (settings[Certificate + ":Path"] is not { Length: > 0 } path) return ServerCheck.Note(Group, "certificate.none");
        try
        {
            using var certificate = settings[Certificate + ":KeyPath"] is { Length: > 0 } key ? X509Certificate2.CreateFromPemFile(path, key)
                : X509CertificateLoader.LoadPkcs12FromFile(path, settings[Certificate + ":Password"], X509KeyStorageFlags.EphemeralKeySet);
            return Until(certificate.NotAfter, now);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return ServerCheck.Stop(Group, "certificate.file", path, ex.Message); }
    }

    public ServerCheck Until(DateTime end, DateTime now)
    {
        var day = $"{end:yyyy-MM-dd}";
        return end <= now ? ServerCheck.Stop(Group, "certificate", day) : end <= now.AddDays(WarnDays) ? ServerCheck.Note(Group, "certificate", day) : ServerCheck.Good(Group, "certificate", day);
    }

    /// <summary>The address people open. A passkey and the cookie of the sign-in need https, except on the server itself.</summary>
    public async Task<ServerCheck> AddressAsync(string? address, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var open)) return ServerCheck.Stop(Group, "address", address ?? "");
        if (open.Scheme != Uri.UriSchemeHttps && !open.IsLoopback) return ServerCheck.Stop(Group, "address.https", address);
        try { await Dns.GetHostAddressesAsync(open.Host, ct); }
        catch (SocketException) { return ServerCheck.Note(Group, "address", address); }   // the line says that the name is not known here
        return ServerCheck.Good(Group, "address", address);
    }

    public ServerCheck Proxy(string? setting)
    {
        try { return TrustedProxies.Read(setting).Count == 0 ? ServerCheck.Note(Group, "proxy") : ServerCheck.Good(Group, "proxy", setting); }
        catch (InvalidOperationException) { return ServerCheck.Stop(Group, "proxy", setting); }   // the line names the setting that cannot be read
    }
}
