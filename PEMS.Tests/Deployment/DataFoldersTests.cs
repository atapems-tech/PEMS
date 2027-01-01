using Microsoft.Extensions.Configuration;
using PEMS.Web.Configuration;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1578: one data folder answers every path; without it each file keeps its place.</summary>
public sealed class DataFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pems-data-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void Without_the_setting_nothing_moves()
    {
        var folders = new DataFolders("");
        Assert.Null(folders.Root);
        Assert.Empty(folders.All);
        Assert.Empty(folders.Refused());
        Assert.Equal(Path.Combine(_root, "logs", "x.log"), folders.PathOf(Path.Combine("logs", "x.log"), _root));
    }

    [Fact]
    public void A_relative_path_lies_below_the_data_folder_and_a_full_one_stays()
    {
        var folders = new DataFolders(_root);
        Assert.Equal(Path.Combine(_root, "uploads"), folders.Uploads);
        Assert.Equal(Path.Combine(_root, "logs", "x.log"), folders.PathOf(Path.Combine("logs", "x.log"), Path.GetTempPath()));
        var own = Path.Combine(Path.GetTempPath(), "own");
        Assert.Equal(own, folders.PathOf(own, _root));
        Assert.Throws<InvalidOperationException>(() => new DataFolders("data"));   // a service has another current folder than a console
    }

    [Fact]
    public void Missing_folders_are_made_and_one_that_cannot_be_used_is_named()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "keys"), "a file in the place of the folder");
        var folders = new DataFolders(_root);
        Assert.Equal(folders.Keys, Assert.Single(folders.Refused()).Key);
        Assert.True(Directory.Exists(folders.Secrets));
        Assert.Empty(Directory.GetFiles(folders.Secrets!));
    }

    [Fact]
    public void The_settings_of_the_data_folder_are_read_the_secrets_last()
    {
        var folders = new DataFolders(_root);
        foreach (var folder in new[] { folders.Settings!, folders.Secrets! }) Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folders.Settings!, "a.env"), "A__X=1\nA__Y=1\nA__Z=1\nData__Directory=\n");
        File.WriteAllText(Path.Combine(folders.Settings!, "b.env"), "A__Y=2\nA__Z=2\n");
        File.WriteAllText(Path.Combine(folders.Secrets!, "a.env"), "A__Z=3\n");
        var configuration = new ConfigurationManager();
        configuration[DataFolders.Setting] = _root;

        var read = configuration.AddPemsEnvFiles("Production", _root)[^1];

        Assert.Equal(("1", "2", "3"), (configuration["A:X"], configuration["A:Y"], configuration["A:Z"]));
        Assert.Equal(3, read.LoadedFiles.Count);
        Assert.Equal(_root, DataFolders.Of(configuration).Root);   // the empty line of a moved file does not take the folder away
    }
}
