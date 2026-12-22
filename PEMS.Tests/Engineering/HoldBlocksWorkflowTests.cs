using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Documents;

namespace PEMS.Tests.Engineering;

/// <summary>
/// طبق بخش M ممیزی (بند ۱۵ - Hold Business Rules): سرور واقعاً Approve/Issue را روی مدرک Hold
/// مسدود می‌کند - این تست‌ها گارد را از طریق موتور گردش‌کار واقعی (نه شبیه‌سازی) بررسی می‌کنند.
/// </summary>
public class HoldBlocksWorkflowTests : EngineeringWorkflowTestBase
{
    // the place and the release of a hold are the actions of the model documents.item (definition tests); here only the flag the workflow reads is set
    private async Task SetHoldAsync(PEMS.Domain.Entities.EngineeringDocument doc, bool on) { doc.IsOnHold = on; await Ctx.SaveChangesAsync(); }

    private async Task<PEMS.Domain.Entities.EngineeringDocument> CreateCheckedDocumentAsync()
    {
        var doc = CreateDraftDocument();
        await WorkflowService.SubmitAsync(doc.DocumentId, null, 1, ManagerRole);
        await WorkflowService.CheckAsync(doc.DocumentId, "checked", 1, SupervisorRole);
        return doc;
    }

    [Fact]
    public async Task ApproveAsync_OnHeldDocument_Throws()
    {
        var doc = await CreateCheckedDocumentAsync();

        await SetHoldAsync(doc, true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => WorkflowService.ApproveAsync(doc.DocumentId, "approve attempt", 1, ManagerRole));
    }

    [Fact]
    public async Task ApproveAsync_AfterHoldReleased_Succeeds()
    {
        var doc = await CreateCheckedDocumentAsync();

        await SetHoldAsync(doc, true);
        await SetHoldAsync(doc, false);

        await WorkflowService.ApproveAsync(doc.DocumentId, "approve", 1, ManagerRole);

        Assert.Equal("Approved", doc.Status);
    }

    [Fact]
    public async Task CreateRevision_NotBlockedByHold()
    {
        // طبق تصمیم طراحی صریح‌شده: Hold کار در حال انجام روی مدرک را مسدود نمی‌کند - فقط
        // Approve/Issue (که «نهایی‌سازی» محسوب می‌شوند) را مسدود می‌کند. ساخت رویژن جدید دقیقاً
        // همان کاری است که باید برای رفع Hold انجام شود.
        var doc = CreateDraftDocument();

        await SetHoldAsync(doc, true);

        Ctx.DocumentRevisions.Add(new PEMS.Domain.Entities.DocumentRevision
        {
            DocumentId = doc.DocumentId,
            RevisionNo = "01",
            Status = "Draft"
        });

        // نباید هیچ استثنایی پرتاب شود
        await Ctx.SaveChangesAsync();

        var reloaded = await Ctx.EngineeringDocuments.FindAsync(doc.DocumentId);
        Assert.True(reloaded!.IsOnHold);
    }
}
