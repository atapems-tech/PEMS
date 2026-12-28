using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Security;

/// <summary>
/// SCRUM-767, SCRUM-1402, heavy: a file of a letter opens for whoever may open the letter, and for nobody else, by the shipped letter model on a throwaway SQL Server database (one for all cases).
/// </summary>
public sealed class LetterFileAccessSqlTests(LetterFileAccessSqlTests.World world) : IClassFixture<LetterFileAccessSqlTests.World>
{
    private const string Model = "correspondence.letter";
    private const string Author = "file-author", Recipient = "file-recipient", Stranger = "file-stranger", Approver = "file-approver", Referred = "file-referred";
    private const string Reader = RecordFileRig.Reader, Manager = RecordFileRig.Manager, NoRights = RecordFileRig.NoRights;

    /// <summary>The five people, each a user with an employee, and the letter model bound to its table.</summary>
    public sealed class World : IAsyncLifetime
    {
        private DisposableSqlDatabase? _sql;
        public DisposableSqlDatabase Sql => _sql!;
        public Dictionary<string, (int UserId, int EmployeeId)> People { get; } = [];

        public async Task InitializeAsync()
        {
            _sql = await DisposableSqlDatabase.CreateAsync();
            await using var db = _sql.NewContext();
            var department = new Department { Code = "FILE-D", Name = "Files", IsActive = true };
            var discipline = new Discipline { Code = "FILE-X", Name = "Files" };
            db.AddRange(department, discipline);
            await db.SaveChangesAsync();
            foreach (var name in new[] { Author, Recipient, Stranger, Approver, Referred })
            {
                var employee = new Employee { PersonnelCode = name, FirstName = name, LastName = "Test", DepartmentId = department.DepartmentId, DisciplineId = discipline.DisciplineId };
                db.Employees.Add(employee);
                await db.SaveChangesAsync();
                var user = new ApplicationUser { UserName = name, NormalizedUserName = name.ToUpperInvariant(), FullName = name, EmployeeId = employee.EmployeeId };
                db.Users.Add(user);
                await db.SaveChangesAsync();
                People[name] = (user.Id, employee.EmployeeId);
            }
            foreach (var slug in new[] { "letter", "letter-recipient", "letter-approval-step", "letter-referral" })   // as at start: the letter and what its access asks
                Assert.Empty(ModelAdoptions.Register(ModelRecords.Parse("correspondence", slug, ShippedDefinitions.Payload("model", "correspondence." + slug)), EntityCatalog.Default(), db.Model));
        }

        public async Task DisposeAsync()
        {
            if (_sql is not null) await _sql.DisposeAsync();
        }
    }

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
    public async Task The_file_of_a_letter_opens_for_whoever_may_open_the_letter(string user, string role, string status, string level, bool allowed)
        => Assert.All(await OpenAsync(user, role, status, level), answer => Assert.IsType(allowed ? typeof(FileStreamResult) : typeof(ForbidResult), answer));

    [Theory]
    [InlineData(Author, Reader)]
    [InlineData(Stranger, "SystemAdmin")]
    public async Task The_file_of_a_removed_letter_is_closed_as_its_page_is(string user, string role)
        => Assert.All(await OpenAsync(user, role, "Sent", "Public", active: false), answer => Assert.IsType<ForbidResult>(answer));

    private async Task<IActionResult[]> OpenAsync(string user, string role, string status, string level, bool active = true)
    {
        await using var db = world.Sql.NewTables();
        var letter = new Letter
        {
            LetterType = "Internal", LetterNumber = "T-" + Guid.NewGuid().ToString("N")[..12], Subject = "Subject", Body = "<p>Body</p>", LetterDate = DateTime.Today,
            Status = status, ConfidentialityLevel = level, RegisteredById = world.People[Author].UserId, IsActive = active,
        };
        db.Letters.Add(letter);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO LetterRecipients (LetterId, EmployeeId, RecipientType, IsRead, CreatedDate)
            VALUES ({letter.LetterId}, {world.People[Recipient].EmployeeId}, 'To', 0, SYSDATETIME());
            INSERT INTO LetterApprovalSteps (LetterId, StepOrder, ApproverUserId, Status, CreatedDate)
            VALUES ({letter.LetterId}, 1, {world.People[Approver].UserId}, 'Pending', SYSDATETIME());
            """);
        db.Set<LetterReferral>().Add(new LetterReferral { LetterId = letter.LetterId, ReferredToEmployeeId = world.People[Referred].EmployeeId });
        return await RecordFileRig.OpenAsync(db, new DocumentAttachment { LetterId = letter.LetterId }, StubDefinitions.Without(null, RecordFileRig.Shipped(Model)), user, role);
    }
}
