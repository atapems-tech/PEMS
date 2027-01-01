using PEMS.Application.Checks;
using PEMS.Web.Configuration;

namespace PEMS.Web.Checks;

/// <summary>The data folder and the folders in it. One that is not there yet is not made here.</summary>
public sealed class FolderChecks : IServerCheckGroup
{
    public string Group => "folders";

    public Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct) => Task.FromResult(Of(input.Settings[DataFolders.Setting]));

    public IReadOnlyList<ServerCheck> Of(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return [ServerCheck.Note(Group, "folders.none")];
        if (!Path.IsPathFullyQualified(directory.Trim())) return [ServerCheck.Stop(Group, "folders.path", directory)];
        var folders = new DataFolders(directory);
        if (!Directory.Exists(folders.Root))
            return [Directory.Exists(Path.GetPathRoot(folders.Root)) ? ServerCheck.Good(Group, "folders.new", folders.Root) : ServerCheck.Stop(Group, "folders.drive", folders.Root)];
        var refused = folders.Refused(make: false);
        return refused.Count == 0 ? [ServerCheck.Good(Group, "folders.write", folders.Root)]
            : refused.Select(r => ServerCheck.Stop(Group, "folders.write", r.Key, r.Value)).ToList();
    }
}
