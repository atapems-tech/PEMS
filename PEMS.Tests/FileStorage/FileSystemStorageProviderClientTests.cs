using PEMS.Domain.Entities;
using PEMS.Infrastructure.FileStorage;

namespace PEMS.Tests.FileStorage;

/// <summary>The connection test of a folder, on a real temporary folder.</summary>
public sealed class FileSystemStorageProviderClientTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pems_storage_test_" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task A_folder_that_can_be_used_passes_every_step_and_keeps_no_file()
    {
        var result = await new FileSystemStorageProviderClient(_root).TestConnectionAsync();

        Assert.Equal(StorageHealthStatuses.Online, result.OverallStatus);
        Assert.Equal(["Connection", "RootPath", "Write", "Read", "Delete"], result.Steps.Select(s => s.Step));
        Assert.All(result.Steps, step => Assert.True(step.Pass, $"{step.Step} failed: {step.Detail}"));
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_root_that_is_a_file_is_offline_and_nothing_is_thrown()
    {
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "taken");
        await File.WriteAllTextAsync(file, "x");

        var result = await new FileSystemStorageProviderClient(file).TestConnectionAsync();

        Assert.Equal(StorageHealthStatuses.Offline, result.OverallStatus);
        Assert.Equal(["Connection"], result.Steps.Select(s => s.Step));
    }
}
