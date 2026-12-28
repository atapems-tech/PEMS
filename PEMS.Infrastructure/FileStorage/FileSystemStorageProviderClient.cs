using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using static PEMS.Shared.Localization.CurrentText;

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
            return Ends(StorageHealthStatuses.Offline, T("مسیر ریشه در دسترس نیست.", "The root path is not reachable."));
        }
        Add("Connection", true);
        Add("RootPath", true, rootPath);

        var probe = Path.Combine(rootPath, StorageConnectionTest.ProbePath());
        var written = await TryAsync("Write", async () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(probe)!);
            await File.WriteAllBytesAsync(probe, StorageConnectionTest.ProbeContent().ToArray(), cancellationToken);
        }, T("دسترسی نوشتن به مسیر ذخیره‌سازی وجود ندارد.", "No write access to the storage path."),
            T("نوشتن فایل روی ذخیره‌سازی ناموفق بود.", "Writing the file to storage failed."));
        if (!written) return Ends(StorageHealthStatuses.PermissionDenied, T("نوشتن آزمایشی ناموفق بود.", "The test write failed."));

        await TryAsync("Read", () => File.ReadAllBytesAsync(probe, cancellationToken),
            T("دسترسی خواندن از مسیر ذخیره‌سازی وجود ندارد.", "No read access to the storage path."),
            T("خواندن فایل از ذخیره‌سازی ناموفق بود.", "Reading the file from storage failed."));
        await TryAsync("Delete", () => { File.Delete(probe); return Task.CompletedTask; },
            T("دسترسی حذف از مسیر ذخیره‌سازی وجود ندارد.", "No delete access to the storage path."),
            T("حذف فایل از ذخیره‌سازی ناموفق بود.", "Deleting the file from storage failed."));
        return Ends(result.Steps.All(x => x.Pass) ? StorageHealthStatuses.Online : StorageHealthStatuses.PermissionDenied);
    }
}
