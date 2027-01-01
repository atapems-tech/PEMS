using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Installing;

[SupportedOSPlatform("windows")]
public sealed class WindowsMachine : IMachine, IDisposable
{
    private static readonly TimeSpan StopTime = TimeSpan.FromMinutes(2);

    // only this server is asked, by its own certificate, which nobody else has to trust
    private readonly HttpClient _here = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri!.IsLoopback
    }) { Timeout = TimeSpan.FromSeconds(10) };

    public void Dispose() => _here.Dispose();

    public bool HasService(string name) => ServiceController.GetServices().Any(s => s.ServiceName.Equals(name, StringComparison.OrdinalIgnoreCase));

    public async Task MakeServiceAsync(string name, string program, IReadOnlyDictionary<string, string> environment, CancellationToken ct)
    {
        await RunAsync("sc.exe", ["create", name, "binPath=", $"\"{program}\"", "start=", "auto", "obj=", Installation.AccountOf(name), "DisplayName=", name], ct);
        await RunAsync("sc.exe", ["description", name, "PEMS: the web server and its background jobs."], ct);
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

    public Task OpenDatabaseAsync(string connectionString, string account, CancellationToken ct) => DatabaseAccess.LetInAsync(connectionString, account, ct);

    public Task OpenPortAsync(string rule, int port, CancellationToken ct) => RunAsync("netsh.exe", ["advfirewall", "firewall", "add", "rule", $"name={rule}",
        "dir=in", "action=allow", "protocol=TCP", "localport=" + port.ToString(CultureInfo.InvariantCulture)], ct);

    public Task ClosePortAsync(string rule) => RunAsync("netsh.exe", ["advfirewall", "firewall", "delete", "rule", $"name={rule}"], CancellationToken.None);

    public async Task<(string State, string? Reason)?> StateAsync(int port, CancellationToken ct)
    {
        try
        {
            using var answer = await _here.GetAsync($"https://localhost:{port}/health/ready", ct);
            using var told = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
            return (told.RootElement.GetProperty("state").GetString()!, told.RootElement.GetProperty("reason").GetString());
        }
        // the answer: not yet
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested) { return null; }
    }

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
