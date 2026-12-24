using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Web;

/// <summary>
/// Phase 3 مکاتبات - صفحات و Controller: پاسخ با قالب و نشانه‌ها، پیش‌نمایش/راهنمای نشانه‌ها در مدیریت قالب،
/// دکمه‌ی اجرای دستی یادآوری فقط برای SystemAdmin، و کلیدهای Localization.
/// </summary>
public class LetterPhase3ViewTests
{
    private sealed class FakeUser : ICurrentUserService
    {
        public int? UserId { get; init; } = 5;
        public string? UserName { get; init; } = "sara";
        public string? FullName { get; init; } = "Sara <Admin>";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles { get; init; } = new[] { "Staff" };
    }

    private sealed class FakeReminders : ILetterReminderService
    {
        public int Calls { get; private set; }
        public Task<LetterReminderResult> SendDueRemindersAsync(DateTime? now = null)
        {
            Calls++;
            return Task.FromResult(new LetterReminderResult { ReferralReminders = 2, ResponseReminders = 1, SkippedDuplicates = 4 });
        }
    }

    // ------------------------------------------------------------------ manual reminder run

    // SCRUM-716: the manual run is the operation Letter.SendReminders
    private static PEMS.Web.Functions.Correspondence.LetterFunctions RemindersOperations(ILetterReminderService? reminders, params string[] roles)
        => new(PemsDbContextFactory.CreateInMemory("LetterOps_" + Guid.NewGuid()), new FakeLetterService(), null!, null!, null!, new FakeUser { Roles = roles }, new FakePermissionService(), null!, null, null, reminders);

    [Fact]
    public async Task SendReminders_IsForbiddenForNonAdmins_AndNeverRunsTheJob()
    {
        var reminders = new FakeReminders();
        var ops = RemindersOperations(reminders, "Staff");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ops.SendRemindersAsync());
        Assert.Equal(0, reminders.Calls);
    }

    [Fact]
    public async Task SendReminders_RunsOnceForSystemAdmin_ThenReportsWhatWasSent()
    {
        var reminders = new FakeReminders();
        var ops = RemindersOperations(reminders, "SystemAdmin");

        var result = await ops.SendRemindersAsync();

        Assert.True(result.Success);
        Assert.Equal(1, reminders.Calls);
        Assert.Contains("2 referral", result.Error);
        Assert.Contains("1 response", result.Error);
        Assert.Contains("4 already sent today", result.Error);
    }

    [Fact]
    public async Task SendReminders_WithoutTheService_IsRefused()
    {
        var result = await RemindersOperations(null, "SystemAdmin").SendRemindersAsync();

        Assert.False(result.Success);
    }

    // ------------------------------------------------------------------ localization

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        var root = Environment.GetEnvironmentVariable("PEMS_REPO_ROOT");
        if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, relative))) return Path.Combine(root, relative);
        throw new FileNotFoundException("Repository file not found (set PEMS_REPO_ROOT when running from a copied output folder): " + relative);
    }

}
