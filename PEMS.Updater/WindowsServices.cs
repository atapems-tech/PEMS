using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace PEMS.Updater;

/// <summary>What the updater does with the services of Windows.</summary>
public interface IServices
{
    /// <summary>The program a service runs; null when there is no such service.</summary>
    string? ProgramOf(string service);
    void PointTo(string service, string program);
    bool IsStopped(string service);
    void Start(string service);
    Task StopAsync(string service, CancellationToken ct);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsServices : IServices
{
    private static readonly TimeSpan StopTime = TimeSpan.FromMinutes(5);

    public string? ProgramOf(string service)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}");
        return (key?.GetValue("ImagePath") as string)?.Trim('"');
    }

    public void PointTo(string service, string program)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), ["config", service, "binPath=", $"\"{program}\""])
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
        };
        using var run = Process.Start(start)!;
        var said = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        if (run.ExitCode != 0) throw new InvalidOperationException($"The service {service} could not be pointed to {program}: {said.Trim()}");
    }

    public bool IsStopped(string service)
    {
        using var it = new ServiceController(service);
        return it.Status == ServiceControllerStatus.Stopped;
    }

    public void Start(string service)
    {
        using var it = new ServiceController(service);
        try { it.Start(); }
        catch (InvalidOperationException) when (!IsStopped(service)) { }   // Windows was faster
    }

    public Task StopAsync(string service, CancellationToken ct) => Task.Run(() =>
    {
        using var it = new ServiceController(service);
        if (it.Status == ServiceControllerStatus.Stopped) return;
        if (it.Status != ServiceControllerStatus.StopPending) it.Stop();
        it.WaitForStatus(ServiceControllerStatus.Stopped, StopTime);
    }, ct);
}
