using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;
using PEMS.Licensing.Crypto;
using PEMS.Persistence.Initialization;
using PEMS.Shared.Updates;

namespace PEMS.Web.Installing;

[SupportedOSPlatform("windows")]
public sealed class WindowsMachine : IMachine, IDisposable
{
    private static readonly TimeSpan StopTime = TimeSpan.FromMinutes(2);

    private readonly LocalProgram _here = new();

    public void Dispose() => _here.Dispose();

    public IReadOnlyList<InstallAnswers> Installed() => InstalledHere();

    public static IReadOnlyList<InstallAnswers> InstalledHere()
    {
        using var programs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        var records = new List<InstallAnswers>();
        foreach (var name in programs?.GetSubKeyNames() ?? [])
        {
            using var entry = programs!.OpenSubKey(name);
            if (entry?.GetValue("DisplayName") is not string shown || !shown.StartsWith("PEMS (", StringComparison.Ordinal)) continue;
            if (entry.GetValue("InstallLocation") is string folder && Path.Combine(folder, InstalledNames.Record) is var record && File.Exists(record))
                records.Add(InstallAnswers.Read(record));
        }
        return records;
    }

    private static string MenuFile(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), name + ".url");

    public void PutInMenu(string name, Uri address) => File.WriteAllText(MenuFile(name), $"[InternetShortcut]\r\nURL={address.AbsoluteUri}\r\n");

    public void TakeFromMenu(string name) => File.Delete(MenuFile(name));

    public bool HasService(string name) => ServiceController.GetServices().Any(s => s.ServiceName.Equals(name, StringComparison.OrdinalIgnoreCase));

    public async Task MakeServiceAsync(string name, string program, IReadOnlyDictionary<string, string> environment, CancellationToken ct, bool ofWindows = false)
    {
        var shown = environment.ContainsKey(Installation.TestVariable) ? name + " (test)" : name;
        await RunAsync("sc.exe", ["create", name, "binPath=", $"\"{program}\"", "start=", "auto", "obj=", ofWindows ? "LocalSystem" : Installation.AccountOf(name), "DisplayName=", shown], ct);
        await RunAsync("sc.exe", ["description", name, ofWindows ? "PEMS: puts a new version beside the running one and changes over." : "PEMS: the web server and its background jobs."], ct);
        // after a crash and after an end with an error: 5 s, 30 s, then every minute; counted anew after a day
        await RunAsync("sc.exe", ["failure", name, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000"], ct);
        await RunAsync("sc.exe", ["failureflag", name, "1"], ct);
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}", writable: true)
            ?? throw new InvalidOperationException($"Windows did not keep the service {name}.");
        key.SetValue("Environment", environment.Select(e => $"{e.Key}={e.Value}").ToArray(), RegistryValueKind.MultiString);
    }

    public async Task DeleteServiceAsync(string name)
    {
        if (!HasService(name)) return;
        await StopServiceAsync(name);
        await RunAsync("sc.exe", ["delete", name], CancellationToken.None);
    }

    public Task StopServiceAsync(string name) => Task.Run(() =>
    {
        using var service = new ServiceController(name);
        if (service.Status == ServiceControllerStatus.Stopped) return;
        if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
        service.WaitForStatus(ServiceControllerStatus.Stopped, StopTime);
    });

    public void StartService(string name)
    {
        using var service = new ServiceController(name);
        service.Start();
    }

    public bool IsStopped(string name)
    {
        using var service = new ServiceController(name);
        return service.Status == ServiceControllerStatus.Stopped;
    }

    public void Protect(string folder, IReadOnlyList<string> accounts, bool readers = false)
    {
        var rights = new DirectorySecurity();
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        rights.AddAccessRule(Rule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl));
        rights.AddAccessRule(Rule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl));
        if (readers) rights.AddAccessRule(Rule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute));
        foreach (var account in accounts) rights.AddAccessRule(Rule(new NTAccount(account), FileSystemRights.Modify));
        new DirectoryInfo(folder).SetAccessControl(rights);
    }

    public bool Allow(string folder, string account)
    {
        try
        {
            var at = new DirectoryInfo(folder);
            var rights = at.GetAccessControl();
            rights.AddAccessRule(Rule(new NTAccount(account).Translate(typeof(SecurityIdentifier)), FileSystemRights.Modify));
            at.SetAccessControl(rights);
            return true;
        }
        catch (IdentityNotMappedException) { return false; }   // the answer: Windows does not know this account
    }

    public void LetUseLicenceKey(string instance, string account) => new CngInstallKeyStore(instance).LetIn(account);

    public Task OpenDatabaseAsync(string connectionString, string account, CancellationToken ct) => DatabaseAccess.LetInAsync(connectionString, account, ct);

    public Task OpenPortAsync(string rule, int port, CancellationToken ct) => RunAsync("netsh.exe", ["advfirewall", "firewall", "add", "rule", $"name={rule}",
        "dir=in", "action=allow", "protocol=TCP", "localport=" + port.ToString(CultureInfo.InvariantCulture)], ct);

    public Task ClosePortAsync(string rule) => RunAsync("netsh.exe", ["advfirewall", "firewall", "delete", "rule", $"name={rule}"], CancellationToken.None);

    public async Task<(string State, string? Reason)?> StateAsync(int port, CancellationToken ct)
        => await _here.StateAsync(port, ct) is { } answer ? (answer.State, answer.Reason) : null;

    private static FileSystemAccessRule Rule(IdentityReference who, FileSystemRights rights)
        => new(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

    private static async Task RunAsync(string program, string[] arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
        };
        using var run = Process.Start(start)!;
        var said = await run.StandardOutput.ReadToEndAsync(ct);
        await run.WaitForExitAsync(ct);
        if (run.ExitCode != 0) throw new InvalidOperationException($"{program} {arguments[0]} ended with {run.ExitCode}: {said.Trim()}");
    }
}
