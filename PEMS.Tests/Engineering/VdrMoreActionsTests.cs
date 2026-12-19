using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.WorkflowPlatform.Entities;
using PEMS.Web.Functions.Documents;
using PEMS.Web.Functions.Vdr;

namespace PEMS.Tests.Engineering;

/// <summary>
/// SCRUM-559 (owner decision 2026-11-10): VDR details gets a More actions menu: edit item details, generate numbers (link to Admin),
/// hold / release (the shared document hold) and deactivate (soft delete). A held or deactivated item takes no review step.
/// </summary>
public class VdrMoreActionsTests
{
    private static PEMSDbContext NewDb() => new(new DbContextOptionsBuilder<PEMSDbContext>()
        .UseInMemoryDatabase("vdrma_" + Guid.NewGuid().ToString("N"))
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static async Task<(PEMSDbContext Db, VDRService Service, int ItemId)> NewAsync()
    {
        var db = NewDb();
        var project = new Project { ProjectCode = "PPJPC", ProjectName = "Polymer Plant Development", IsActive = true };
        var vendor = new Vendor { Name = "Hiva Sanat", IsActive = true };
        db.AddRange(project, vendor);
        await db.SaveChangesAsync();
        db.Equipments.AddRange(
            new Equipment { TagNumber = "P-101A", Name = "Pump", ProjectId = project.ProjectId },
            new Equipment { TagNumber = "K-201", Name = "Compressor", ProjectId = project.ProjectId });
        var item = new VDRItem
        {
            SequenceNo = 1, ProjectId = project.ProjectId, VendorId = vendor.VendorId, DocumentTypeCode = "LST", DocumentNumber = "J-88-HSC-HV-LST-1040-0144-013",
            DocumentNo = "J-88-HSC-HV-LST-1040-0144-013", Title = "Sub-Vendor List", DocumentKind = "VDR", DocumentDescription = "Sub-Vendor List for Exhaust Fan",
            WorkflowStatus = "Closed", IsActive = true
        };
        db.VDRItems.Add(item);
        await db.SaveChangesAsync();
        return (db, new VDRService(db), item.DocumentId);
    }

    [Fact]
    public async Task A_held_item_shows_the_open_hold_and_takes_no_review_step_until_it_is_released()
    {
        var (db, service, id) = await NewAsync();
        var holds = new DocumentHoldService(db);
        var workflow = new VdrWorkflowService(db, new FakeWorkflowRuntime(), new FakeLetterService());

        await holds.PlaceHoldAsync(id, "vendor sent the wrong revision", null, null);

        var dto = (await service.GetByIdAsync(id))!;
        Assert.Equal((true, "vendor sent the wrong revision"), (dto.IsOnHold, dto.HoldReason));
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => workflow.SubmitForReviewAsync(id, 1, "VT-1", null, "IFA", null, null, new[] { "DocumentController" }));
        Assert.Contains("Hold", ex.Message);
        await Assert.ThrowsAnyAsync<Exception>(() => workflow.LeadReviewAsync(id, "AP", null, null, 1, new[] { "EngineeringManager" }));

        await holds.ReleaseHoldAsync(id, "correct revision received", null);
        Assert.False((await service.GetByIdAsync(id))!.IsOnHold);
    }

    [Fact]
    public async Task A_deactivated_item_takes_no_review_step()
    {
        var (db, _, id) = await NewAsync();
        var workflow = new VdrWorkflowService(db, new FakeWorkflowRuntime(), new FakeLetterService());
        (await db.VDRItems.SingleAsync(x => x.DocumentId == id)).IsActive = false;   // deactivated (SCRUM-1250: the action is the definition vdr-deactivate now)
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => workflow.SubmitForReviewAsync(id, 1, "VT-1", null, "IFA", null, null, new[] { "DocumentController" }));
        Assert.Contains("غیرفعال", ex.Message);
    }

    // ------------------------------------------------------------ page, grants

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { SupportedReleases.RepoRoot() }.Concat(parts).ToArray()));


    [Fact]
    public void Hold_grants_follow_engineering_documents_for_new_and_existing_databases()
    {
        var seed = Read("PEMS.Persistence", "Servises", "PermissionService.cs");
        Assert.Contains("New(SystemRoles.EngineeringManager, \"VDR\", create: true, edit: true, del: true, approve: true, hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.EngineeringSupervisor, \"VDR\", hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.DocumentController, \"VDR\", create: true, edit: true, hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.DisciplineEngineer, \"VDR\", edit: true, approve: true, hold: true)", seed);

        var file = Directory.GetFiles(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Migrations", "Migrations"), "*_Scrum559VdrHoldGrants.cs")
            .Single(f => !f.EndsWith(".Designer.cs", StringComparison.Ordinal));
        var sql = File.ReadAllText(file).Replace("\r\n", "\n");
        Assert.Contains("SET [CanHold] = 1, [CanReleaseHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] IN (N'EngineeringManager', N'DocumentController', N'EngineeringSupervisor')", sql);
        Assert.Contains("SET [CanHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] = N'DisciplineEngineer'", sql);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
    }
}
