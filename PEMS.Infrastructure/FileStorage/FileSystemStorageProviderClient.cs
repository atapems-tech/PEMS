using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using static PEMS.Application.Definitions.EngineWords;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>One implementation for Local and NetworkShare: to .NET a network path and a local path are the same.</summary>
public sealed class FileSystemStorageProviderClient(string rootPath) : IStorageProviderClient
{
    public async Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var result = new StorageHealthResultDto();
        void Add(string step, bool pass, string? detail = null) => result.Steps.Add(new() { Step = step, Pass = pass, Detail = detail });
        StorageHealthResultDto Ends(string status, string? message = null)
        {
            result.OverallStatus = status;
            result.Message = message;
            return result;
        }
        async Task<bool> TryAsync(string step, Func<Task> run, string denied, string failed)
        {
            try { await run(); Add(step, true); return true; }
            catch (Exception ex)
            {
                Add(step, false, ex switch { UnauthorizedAccessException => denied, IOException => failed, _ => ex.Message });
                return false;
            }
        }

        try { Directory.CreateDirectory(rootPath); }
        catch (Exception ex)
        {
            Add("Connection", false, ex.Message);
            return Ends(StorageHealthStatuses.Offline, Say("storage.rootPathNotReachable"));
        }
        Add("Connection", true);
        Add("RootPath", true, rootPath);

        var probe = Path.Combine(rootPath, StorageConnectionTest.ProbePath());
        var written = await TryAsync("Write", async () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(probe)!);
            await File.WriteAllBytesAsync(probe, StorageConnectionTest.ProbeContent().ToArray(), cancellationToken);
        }, Say("storage.noWriteAccessStoragePath"),
            Say("storage.writingFileStorageFailed"));
        if (!written) return Ends(StorageHealthStatuses.PermissionDenied, Say("storage.testWriteFailed"));

        await TryAsync("Read", () => File.ReadAllBytesAsync(probe, cancellationToken),
            Say("storage.noReadAccessStoragePath"),
            Say("storage.readingFileStorageFailed"));
        await TryAsync("Delete", () => { File.Delete(probe); return Task.CompletedTask; },
            Say("storage.noDeleteAccessStoragePath"),
            Say("storage.deletingFileStorageFailed"));
        return Ends(result.Steps.All(x => x.Pass) ? StorageHealthStatuses.Online : StorageHealthStatuses.PermissionDenied);
    }
}
