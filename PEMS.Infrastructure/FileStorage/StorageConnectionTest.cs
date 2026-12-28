using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>The connection test of a file server, the same for every protocol: connect and sign in, find the root folder, then write, read and delete
/// one small file. A failed sign-in, an unreachable server or a missing root folder ends the test; every other failed step is reported and the
/// test goes on.</summary>
internal sealed class StorageConnectionTest
{
    /// <summary>The name of the protocol in the messages.</summary>
    public required string Protocol { get; init; }
    public required string RootPath { get; init; }
    public required Func<Task> Connect { get; init; }
    public required Func<Exception, bool> IsSignInRefusal { get; init; }
    public required Func<Task<bool>> RootExists { get; init; }
    public required Func<Task<bool>> Write { get; init; }
    public required Func<Task<bool>> Read { get; init; }
    public required Func<Task<bool>> Delete { get; init; }
    public required Func<Task> Disconnect { get; init; }

    private readonly StorageHealthResultDto _result = new();

    /// <summary>The path of the small file, below the root folder.</summary>
    public static string ProbePath() => $"__pems_healthcheck__/{Guid.NewGuid()}.tmp";

    public static MemoryStream ProbeContent() => new([1, 2, 3]);

    public async Task<StorageHealthResultDto> RunAsync()
    {
        if (!await ConnectsAsync() || !await FindsRootAsync()) return _result;

        await TryAsync("Write", Write);
        await TryAsync("Read", Read);
        await TryAsync("Delete", Delete);
        await Disconnect();

        _result.OverallStatus = _result.Steps.All(x => x.Pass) ? StorageHealthStatuses.Online : StorageHealthStatuses.PermissionDenied;
        return _result;
    }

    private async Task<bool> ConnectsAsync()
    {
        try
        {
            await Connect();
            Add("Connection", true);
            Add("Authentication", true);
            return true;
        }
        catch (Exception ex) when (IsSignInRefusal(ex))
        {
            Add("Connection", true);
            Add("Authentication", false, T("نام کاربری/رمز عبور نادرست است.", "The user name or password is wrong."));
            return Ends(StorageHealthStatuses.AuthenticationFailed, T("احراز هویت ناموفق بود.", "Authentication failed."));
        }
        catch (Exception)
        {
            Add("Connection", false, T("سرور در دسترس نیست یا زمان اتصال به پایان رسید.", "The server is unreachable or the connection timed out."));
            return Ends(StorageHealthStatuses.Offline,
                T($"اتصال به سرور {Protocol} ناموفق بود.", $"Connecting to the {Protocol} server failed."));
        }
    }

    /// <summary>False only when the server says that the root folder is not there; an error of the question itself is a failed step.</summary>
    private async Task<bool> FindsRootAsync()
    {
        try
        {
            var exists = await RootExists();
            Add("RootPath", exists, RootPath);
            if (exists) return true;
            Ends(StorageHealthStatuses.PermissionDenied,
                T("مسیر ریشه‌ی پیکربندی‌شده روی سرور یافت نشد.", "The configured root path was not found on the server."));
            await Disconnect();
            return false;
        }
        catch (Exception ex)
        {
            Add("RootPath", false, ex.Message);
            return true;
        }
    }

    private async Task TryAsync(string step, Func<Task<bool>> run)
    {
        try { Add(step, await run()); }
        catch (Exception ex) { Add(step, false, ex.Message); }
    }

    private void Add(string step, bool pass, string? detail = null)
        => _result.Steps.Add(new StorageHealthStepResultDto { Step = step, Pass = pass, Detail = detail });

    private bool Ends(string status, string message)
    {
        _result.OverallStatus = status;
        _result.Message = message;
        return false;
    }
}
