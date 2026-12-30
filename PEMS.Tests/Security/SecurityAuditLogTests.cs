using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Security;

/// <summary>
/// E24: the general audit log never writes a secret (no password hash, before or after); making and deleting a user or a role assignment writes the fields
/// that are not secret; a change writes before and after, the user and the time.
/// </summary>
public class SecurityAuditLogTests
{
    [Fact]
    public async Task Password_hash_changes_are_masked_and_technical_stamps_are_never_logged()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory("sec-audit-" + Guid.NewGuid());
        ctx.CurrentUserName = "admin";
        var user = new ApplicationUser { UserName = "alice", NormalizedUserName = "ALICE", FullName = "Alice", Email = "a@t.local", PasswordHash = "HASH-OLD-SECRET", SecurityStamp = "stamp-1", ConcurrencyStamp = "c-1" };
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();

        user.PasswordHash = "HASH-NEW-SECRET"; user.SecurityStamp = "stamp-2"; user.FullName = "Alice B";
        await ctx.SaveChangesAsync();

        var logs = await ctx.AuditLogs.AsNoTracking().Where(a => a.EntityName == "ApplicationUser").OrderBy(a => a.AuditLogId).ToListAsync();
        Assert.Equal(new[] { "Insert", "Update" }, logs.Select(l => l.Action).ToArray());
        Assert.All(logs, l => { Assert.Equal("admin", l.UserName); Assert.DoesNotContain("HASH-", l.ChangedFieldsSummary ?? ""); Assert.DoesNotContain("stamp", l.ChangedFieldsSummary ?? "", StringComparison.OrdinalIgnoreCase); });
        Assert.Contains("PasswordHash: [changed]", logs[1].ChangedFieldsSummary);
        Assert.Contains("FullName: Alice -> Alice B", logs[1].ChangedFieldsSummary);          // before -> after
        Assert.Contains("UserName=alice", logs[0].ChangedFieldsSummary);                     // the value it was made with, no secret
    }

    /// <summary>SCRUM-1398: every property marked as a secret is masked, not only the password hash; who, when and that it changed stay.</summary>
    [Fact]
    public async Task A_changed_token_and_a_changed_storage_password_are_logged_without_a_value()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory("sec-audit3-" + Guid.NewGuid());
        ctx.CurrentUserName = "admin";
        var token = new IdentityUserToken<int> { UserId = 5, LoginProvider = "App", Name = "AuthenticatorKey", Value = "KEY-OLD" };
        var storage = new StorageProvider { Name = "Files", Code = "F", RootPath = "/f", EncryptedPassword = "KEY-OLD" };
        ctx.AddRange(token, storage);
        await ctx.SaveChangesAsync();
        token.Value = "KEY-NEW"; storage.EncryptedPassword = "KEY-NEW"; storage.RootPath = "/g";
        await ctx.SaveChangesAsync();
        ctx.RemoveRange(token, storage);
        await ctx.SaveChangesAsync();

        var logs = await ctx.AuditLogs.AsNoTracking().ToListAsync();
        Assert.All(logs, l => { Assert.Equal("admin", l.UserName); Assert.DoesNotContain("KEY-", l.ChangedFieldsSummary ?? ""); });
        Assert.Contains(logs, l => l.Action == "Update" && l.ChangedFieldsSummary == "Value: [changed]");
        var changed = Assert.Single(logs, l => l.EntityName == "StorageProvider" && l.Action == "Update").ChangedFieldsSummary;
        Assert.Contains("EncryptedPassword: [changed]", changed);
        Assert.Contains("RootPath: /f -> /g", changed);
        Assert.Equal(6, logs.Count);   // both rows: made, changed, deleted
    }

    [Fact]
    public async Task Role_assignment_creation_and_removal_record_what_was_granted_to_whom()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory("sec-audit2-" + Guid.NewGuid());
        ctx.CurrentUserName = "admin";
        var assignment = new RoleAssignment { UserId = 5, RoleId = 9, ScopeType = "Discipline", ScopeValue = "3", AssignmentType = "Direct", IsActive = true };
        ctx.RoleAssignments.Add(assignment);
        await ctx.SaveChangesAsync();
        ctx.RoleAssignments.Remove(assignment);
        await ctx.SaveChangesAsync();

        var logs = await ctx.AuditLogs.AsNoTracking().Where(a => a.EntityName == "RoleAssignment").OrderBy(a => a.AuditLogId).ToListAsync();
        Assert.Equal(new[] { "Insert", "Delete" }, logs.Select(l => l.Action).ToArray());
        Assert.All(logs, l => { Assert.Contains("UserId=5", l.ChangedFieldsSummary); Assert.Contains("RoleId=9", l.ChangedFieldsSummary); Assert.Contains("ScopeValue=3", l.ChangedFieldsSummary); });
    }
}
