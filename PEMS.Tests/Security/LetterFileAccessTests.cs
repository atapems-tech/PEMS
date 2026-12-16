using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>
/// SCRUM-767: a file of a letter is open to whoever may open the letter, and to nobody else. Before, any signed-in user could read the attachment of every letter by its number.
/// </summary>
public class LetterFileAccessTests
{
    private const int Author = 101, Recipient = 102, Stranger = 103, Approver = 104, Referred = 105;
    private const string Reader = "Engineer", Manager = "ContractManager", NoRights = "Visitor";
    private static int _id = 70000;

    [Theory]
    // user, role, status, level, may read the file
    [InlineData(Stranger, Reader, "Sent", "Confidential", false)]
    [InlineData(Recipient, Reader, "Sent", "Confidential", true)]
    [InlineData(Referred, Reader, "Sent", "Confidential", true)]
    [InlineData(Author, Reader, "Sent", "Confidential", true)]
    [InlineData(Stranger, Reader, "Sent", "Internal", true)]                // an open level, after sending
    [InlineData(Stranger, Reader, "Draft", "Internal", false)]             // a draft of somebody else
    [InlineData(Recipient, Reader, "Draft", "Internal", false)]
    [InlineData(Author, Reader, "Draft", "Confidential", true)]
    [InlineData(Approver, Reader, "PendingApproval", "Confidential", true)]
    [InlineData(Stranger, Manager, "Draft", "Confidential", true)]         // Correspondence.Approve sees every letter
    [InlineData(Stranger, "SystemAdmin", "Draft", "Confidential", true)]
    [InlineData(Recipient, NoRights, "Sent", "Internal", false)]           // without Correspondence.View the letter page does not open either
    public async Task The_file_of_a_letter_opens_for_whoever_may_open_the_letter(int user, string role, string status, string level, bool allowed)
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        var file = await SeedAsync(ctx, status, level);

        foreach (var answer in new[] { await Controller(ctx, user, role).Download(file), await Controller(ctx, user, role).Preview(file) })
            if (allowed) Assert.IsType<FileStreamResult>(answer);
            else Assert.IsType<ForbidResult>(answer);
    }

    [Fact]
    public async Task The_file_of_a_removed_letter_is_closed_as_its_page_is()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        var file = await SeedAsync(ctx, "Sent", "Public", active: false);
        Assert.IsType<ForbidResult>(await Controller(ctx, Author, Reader).Download(file));
    }

    private static async Task<int> SeedAsync(PEMSDbContext ctx, string status, string level, bool active = true)
    {
        for (var i = 1; i <= 5; i++)
        {
            ctx.Employees.Add(new Employee { EmployeeId = i, FirstName = "E" + i, LastName = "L" + i, IsActive = true });
            ctx.Users.Add(new ApplicationUser { Id = 100 + i, UserName = "u" + i, NormalizedUserName = "U" + i, EmployeeId = i, IsActive = true, FullName = "User " + i });
        }
        var letter = new Letter
        {
            LetterId = Interlocked.Increment(ref _id), LetterType = "Internal", LetterNumber = "T-" + _id, Subject = "Subject", Body = "<p>Body</p>",
            Status = status, ConfidentialityLevel = level, RegisteredById = Author, IsActive = active, LetterDate = DateTime.Today
        };
        ctx.Letters.Add(letter);
        ctx.LetterRecipients.Add(new LetterRecipient { LetterId = letter.LetterId, EmployeeId = 2, RecipientType = "To" });
        ctx.LetterApprovalSteps.Add(new LetterApprovalStep { LetterId = letter.LetterId, ApproverUserId = Approver });
        ctx.LetterReferrals.Add(new LetterReferral { LetterId = letter.LetterId, ReferredToEmployeeId = 5 });
        var file = new DocumentAttachment { LetterId = letter.LetterId, FileName = "note.txt", FileExtension = ".txt", FilePath = "letters/note.txt", MimeType = "text/plain", IsActive = true };
        ctx.DocumentAttachments.Add(file);
        await ctx.SaveChangesAsync();
        return file.AttachmentId;
    }

    private static FilesController Controller(PEMSDbContext ctx, int user, string role) => new(ctx, new CurrentUser(user, role), new Rights(), new Storage())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
    };

    private sealed class CurrentUser(int id, string role) : ICurrentUserService
    {
        public int? UserId => id;
        public string? UserName => "u" + (id - 100);
        public string? FullName => "User";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [role];
    }

    /// <summary>The rights of the three roles of this test: every role but the visitor views letters, the manager approves them.</summary>
    private sealed class Rights : IAccessControlService
    {
        public Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName)
        {
            Assert.Equal("Correspondence", resourceName);
            var role = roles.Single();
            var allowed = actionName switch { "View" => role != NoRights, "Approve" => role is Manager or "SystemAdmin", _ => false };
            return Task.FromResult(allowed ? AccessDecision.Allow("Test") : AccessDecision.Deny(AccessDecisionReason.DeniedByRole, "test"));
        }

        public Task<AccessDecision> AuthorizeAsync(AccessControlRequest request) => throw new NotSupportedException();
    }

    private sealed class Storage : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => throw new NotSupportedException();
    }
}
