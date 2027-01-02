using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PEMS.Shared.Configuration;
using PEMS.Web.Configuration;
using PEMS.Web.Controllers;

namespace PEMS.Web.Installing;

/// <summary>What a person answered in the installer, or wrote in an answers file for a silent installation: lines of the form of the settings files, each name
/// with <c>Install__</c> before it, and <c>Data__Directory</c>. What is left out has the value given here.</summary>
public sealed partial class InstallAnswers(IReadOnlyDictionary<string, string> given)
{
    public const string Prefix = "Install:";
    public const string DefaultInstance = "PEMS";
    public const string Made = "made", Own = "own";
    private const int FirstPort = 8443;   // of a second installation; the first one has 443

    private readonly Lazy<int> _freePort = new(FreePort);

    public static InstallAnswers Read(string file) => new(EnvFiles.Parse(File.ReadLines(file)));

    /// <summary>The name of the service, so that a server can hold more than one installation.</summary>
    public string Instance => Value("Instance") ?? DefaultInstance;
    /// <summary>It stands beside the real one; its service, its entry in the start menu and its pages say so.</summary>
    public bool IsTest => Value("Test") == "yes";
    public string MenuName => (Instance == DefaultInstance ? "PEMS" : $"PEMS ({Instance})") + (IsTest ? " - test" : "");
    public string ProgramFolder => Path.GetFullPath(Value("ProgramFolder") ?? Path.Combine(Folder(Environment.SpecialFolder.ProgramFiles), Instance));
    public string DataFolder => Path.GetFullPath(Raw(DataFolders.Setting) ?? Path.Combine(Folder(Environment.SpecialFolder.CommonApplicationData), Instance));
    public Uri? Address => ServerSettingsController.AddressOf(Value("Address")
        ?? $"https://{Environment.MachineName.ToLowerInvariant()}{(Port == 443 ? "" : ":" + Port)}");
    public int Port => Value("Port") is not { } given ? Instance == DefaultInstance ? 443 : _freePort.Value
        : int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : 0;
    public string Certificate => Value("Certificate") ?? Made;
    public string? CertificateFile => Value("CertificateFile");
    public string? CertificatePassword => Value("CertificatePassword");
    public bool Firewall => Value("Firewall") == "yes";
    /// <summary>Without a user name the account of the service signs in to the database.</summary>
    public bool ServiceSignsIn => Value("DatabaseUser") is null;
    public string DatabaseServer => Value("DatabaseServer") ?? ".";
    public string DatabaseName => Value("DatabaseName") ?? DatabaseOf(Instance);

    /// <summary>The database an installation gets by its name: PEMSDB, and for PEMS-Test the name PEMSDB_Test.</summary>
    private static string DatabaseOf(string instance) => instance == DefaultInstance ? "PEMSDB"
        : "PEMSDB_" + (instance.StartsWith(DefaultInstance + "-", StringComparison.OrdinalIgnoreCase) ? instance[(DefaultInstance.Length + 1)..] : instance).Replace('-', '_');

    /// <summary>A port nobody listens on, and no installation of this server has, also one that stands still.</summary>
    private static int FreePort()
    {
        var taken = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).ToHashSet();
        if (OperatingSystem.IsWindows()) taken.UnionWith(WindowsMachine.InstalledHere().Select(i => i.Port));
        return Enumerable.Range(FirstPort, 1000).First(port => !taken.Contains(port));
    }

    public string ConnectionString
    {
        get
        {
            var text = new SqlConnectionStringBuilder
            {
                DataSource = DatabaseServer, InitialCatalog = DatabaseName, TrustServerCertificate = true, IntegratedSecurity = ServiceSignsIn
            };
            if (!ServiceSignsIn) (text.UserID, text.Password) = (Value("DatabaseUser")!, Value("DatabasePassword") ?? "");
            return text.ConnectionString;
        }
    }

    /// <summary>The values that are never written to the log.</summary>
    public IEnumerable<string> Secrets => new[] { Value("DatabasePassword"), CertificatePassword }.OfType<string>();

    /// <summary>What cannot be used, one line each.</summary>
    /// <param name="first">A first installation, which needs the agreement.</param>
    public IReadOnlyList<string> Wrong(bool first = false)
    {
        var wrong = given.Keys.Where(k => !Known.Contains(k)).Select(k => $"{k} is not an answer the installer knows.").ToList();
        if (first && Value("Agreement") != "accepted")
            wrong.Add(@"Install__Agreement: read the licence agreement (wwwroot\agreement in the program folder) and write accepted when you accept it.");
        if (!InstanceName().IsMatch(Instance)) wrong.Add("Install__Instance: letters, digits and -, a letter first, at most 32.");
        if (Port is < 1 or > 65535) wrong.Add("Install__Port: a number from 1 to 65535.");
        if (Address is not { Scheme: "https" }) wrong.Add("Install__Address: https and the name of the server, without a path.");
        if (Certificate is not (Made or Own)) wrong.Add($"Install__Certificate: {Made} or {Own}.");
        if (Certificate == Own && !File.Exists(CertificateFile)) wrong.Add("Install__CertificateFile: the file was not found.");
        foreach (var (name, folder) in new[] { ("Install__ProgramFolder", Value("ProgramFolder")), ("Data__Directory", Raw(DataFolders.Setting)) })
            if (folder is not null && !Path.IsPathFullyQualified(folder)) wrong.Add($"{name}: a full path, such as D:\\PEMS.");
        if (wrong.Count == 0 && (Inside(DataFolder, ProgramFolder) || Inside(ProgramFolder, DataFolder)))
            wrong.Add("The program folder and the data folder lie in each other; take two folders side by side.");
        return wrong;
    }

    /// <summary>The settings the checks and the program read, without the secrets.</summary>
    public Dictionary<string, string> Settings() => new()
    {
        ["Kestrel:Endpoints:Https:Url"] = $"https://*:{Port.ToString(CultureInfo.InvariantCulture)}",
        ["Fido2:Origins:0"] = Address!.GetLeftPart(UriPartial.Authority),
        ["Fido2:ServerDomain"] = Address.IdnHost,
    };

    /// <summary>The same installation before it is there: for the checks.</summary>
    public Dictionary<string, string?> ForChecks()
    {
        var all = Settings().ToDictionary(s => s.Key, s => (string?)s.Value);
        all[Installation.InstanceVariable] = Instance;
        (all[DataFolders.Setting], all["ConnectionStrings:" + DatabaseStart.Connection]) = (DataFolder, ConnectionString);
        if (Certificate == Own) (all[ServerCertificate.PathSetting], all[ServerCertificate.PasswordSetting]) = (CertificateFile, CertificatePassword);
        return all;
    }

    /// <summary>What a repair or a removal needs to know later; no secret.</summary>
    public string Record() => string.Join(Environment.NewLine, new Dictionary<string, string>
    {
        ["Install:Instance"] = Instance, ["Install:Test"] = IsTest ? "yes" : "no", ["Install:ProgramFolder"] = ProgramFolder, [DataFolders.Setting] = DataFolder,
        ["Install:Port"] = Port.ToString(CultureInfo.InvariantCulture), ["Install:Address"] = Address!.GetLeftPart(UriPartial.Authority),
        ["Install:Firewall"] = Firewall ? "yes" : "no",
        ["Install:DatabaseServer"] = DatabaseServer, ["Install:DatabaseName"] = DatabaseName,
    }.Select(s => EnvFiles.Line(s.Key, s.Value))) + Environment.NewLine;

    private static readonly HashSet<string> Known = new(new[]
    {
        "Agreement", "Instance", "Test", "ProgramFolder", "Address", "Port", "Certificate", "CertificateFile", "CertificatePassword", "Firewall", "DatabaseServer",
        "DatabaseName", "DatabaseUser", "DatabasePassword",
    }.Select(name => Prefix + name).Append(DataFolders.Setting), StringComparer.OrdinalIgnoreCase);

    private string? Value(string name) => Raw(Prefix + name);
    private string? Raw(string key) => given.GetValueOrDefault(key) is { Length: > 0 } value ? value : null;
    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
    private static bool Inside(string folder, string other)
        => (folder + Path.DirectorySeparatorChar).StartsWith(other.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]{0,31}$")]
    private static partial Regex InstanceName();
}
