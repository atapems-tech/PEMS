using System.Runtime.InteropServices;
using PEMS.Application.Checks;
using PEMS.Web.Configuration;

namespace PEMS.Web.Checks;

/// <summary>The machine: its system, its memory, and the space for the program and its data.</summary>
public sealed class MachineChecks : IServerCheckGroup
{
    // Windows Server 2016, the oldest one the runtime of the program knows
    private const int LowestWindowsBuild = 14393;
    private const int ProgramMb = 2048, DataMb = 5120;

    public string Group => "server";

    public Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct)
    {
        var data = input.Settings[DataFolders.Setting]?.Trim() is { } set && Path.IsPathFullyQualified(set) ? set : AppContext.BaseDirectory;
        IReadOnlyList<ServerCheck> checks =
        [
            Os(OperatingSystem.IsWindows() ? Environment.OSVersion.Version.Build : null),
            Memory(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20),
            Space(Group, "space.program", AppContext.BaseDirectory, FreeMb(AppContext.BaseDirectory), ProgramMb),
            Space(Group, "space.data", data, FreeMb(data), DataMb),
        ];
        return Task.FromResult(checks);
    }

    /// <param name="build">null when the system is not Windows.</param>
    public ServerCheck Os(int? build) => build < LowestWindowsBuild ? ServerCheck.Stop(Group, "system", RuntimeInformation.OSDescription)
        : ServerCheck.Good(Group, "system", RuntimeInformation.OSDescription);

    /// <summary>A machine keeps a part of its memory for itself, so the borders lie a little under 4 and 8 GB.</summary>
    public ServerCheck Memory(long mb) => mb switch
    {
        < 3500 => ServerCheck.Stop(Group, "memory", mb),
        < 7500 => ServerCheck.Note(Group, "memory", mb),
        _ => ServerCheck.Good(Group, "memory", mb),
    };

    /// <param name="free">null when it cannot be read: a folder of another machine.</param>
    public static ServerCheck Space(string group, string key, string folder, long? free, long needed) => free switch
    {
        null => ServerCheck.Note(group, "space.unread", folder, needed),
        { } mb when mb < needed => ServerCheck.Stop(group, key, folder, mb, needed),
        _ => ServerCheck.Good(group, key, folder, free, needed),
    };

    public static long? FreeMb(string folder)
    {
        try { return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder).AvailableFreeSpace >> 20; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return null; }   // the line says that it is not known
    }
}
