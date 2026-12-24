using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Documents;

public class EngineeringDocumentRepository
    : IEngineeringDocumentRepository
{
    private readonly PEMSDbContext _context;


    public EngineeringDocumentRepository(
        PEMSDbContext context)
    {
        _context = context;
    }

    public async Task<EngineeringDocumentSummaryCountsDto> GetSummaryCountsAsync(bool restrictToDiscipline, int? disciplineId)
    {
        var query = _context.EngineeringDocuments.AsNoTracking().Where(x => x.IsActive).AsQueryable();

        if (restrictToDiscipline)
            query = query.Where(x => x.DisciplineId == disciplineId || x.DisciplineId == null);

        var now = DateTime.Now;

        var summary = await query
            .GroupBy(x => 1)
            .Select(g => new EngineeringDocumentSummaryCountsDto
            {
                Total = g.Count(),
                Approved = g.Sum(x => x.Status == "Approved" ? 1 : 0),
                Pending = g.Sum(x => x.Status == "Submitted" || x.Status == "Checked" ? 1 : 0),
                Rejected = g.Sum(x => x.Status == "Rejected" ? 1 : 0),
                Frozen = g.Sum(x => x.IsFrozen ? 1 : 0),
                Overdue = g.Sum(x =>
                    x.PlannedDate != null &&
                    ((x.ActualDate != null && x.ActualDate > x.PlannedDate) ||
                     (x.ActualDate == null && x.PlannedDate < now)) ? 1 : 0)
            })
            .FirstOrDefaultAsync();

        return summary ?? new EngineeringDocumentSummaryCountsDto();
    }

    // طبق Phase E-05C (E-05B §9، ADR-1): سه Query کوچک مستقل - نه یک Join غول‌پیکر روی کل
    // EngineeringDocument. هر سه محدودیت دیسیپلین را جدا اعمال می‌کنند (طبق §3 معماری E-05B،
    // این محدودیت باید روی هر Query اعمال شود، نه فقط لیست اصلی سند).
    public async Task<List<EngineeringRevisionQualityDto>> GetRevisionQualityAsync(
        bool restrictToDiscipline, int? disciplineId, int? minRevisionCount, int? projectId = null)
    {
        var docsQuery = _context.EngineeringDocuments
            .AsNoTracking()
            .Where(x => x.IsActive)
            .Include(x => x.Discipline)
            .Include(x => x.Vendor)
            .AsQueryable();

        if (restrictToDiscipline)
            docsQuery = docsQuery.Where(x => x.DisciplineId == disciplineId || x.DisciplineId == null);

        // طبق E-05B §5 Filter Contract: Project یکی از ابعاد فیلتر Dashboard است - قبلاً این‌جا
        // جا افتاده بود، حین تست روی داده‌ی واقعی (هزاران سند موجود در دیتابیس dev) کشف شد.
        if (projectId.HasValue)
            docsQuery = docsQuery.Where(x => x.ProjectId == projectId.Value);

        var docs = await docsQuery
            .Select(x => new EngineeringRevisionQualityDto
            {
                DocumentId = x.DocumentId,
                DocumentNo = x.DocumentNo,
                Title = x.Title,
                DisciplineName = x.Discipline != null ? x.Discipline.Name : null,
                VendorName = x.Vendor != null ? x.Vendor.Name : null,
                Status = x.Status
            })
            .ToListAsync();

        if (docs.Count == 0)
            return docs;

        var docIds = docs.Select(d => d.DocumentId).ToList();

        // RevisionCount = COUNT(*) - 1 (رویژن ۰۰ همیشه ساخته می‌شود - طبق E-05A §3)
        var revisionCounts = await _context.DocumentRevisions
            .AsNoTracking()
            .Where(r => r.IsActive && docIds.Contains(r.DocumentId))
            .GroupBy(r => r.DocumentId)
            .Select(g => new { DocumentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DocumentId, x => Math.Max(0, x.Count - 1));

        // RejectionCount = تعداد تصمیم‌های Reject در تاریخچه‌ی همه‌ی Instance های این سند
        var rejectionCounts = await _context.WorkflowHistories
            .AsNoTracking()
            .Where(h => h.Decision == "Reject")
            .Join(
                _context.WorkflowInstances.Where(wi =>
                    wi.Module == "EngineeringDocument" && wi.BusinessObjectType == "Document" && docIds.Contains(wi.BusinessObjectId)),
                h => h.WorkflowInstanceId, wi => wi.WorkflowInstanceId,
                (h, wi) => wi.BusinessObjectId)
            .GroupBy(id => id)
            .Select(g => new { DocumentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DocumentId, x => x.Count);

        // FirstPassApproved = طبق Gate اعتبارسنجی‌شده‌ی E-05C (NOT EXISTS correlated subquery،
        // سمت سرور Translate می‌شود - PEMS.Tests/Engineering/FirstPassApprovalPrototypeTests):
        // زودترین Instance (کمترین StartDate) این سند Completed بوده یا نه.
        var instancesQuery = _context.WorkflowInstances
            .AsNoTracking()
            .Where(wi => wi.Module == "EngineeringDocument" && wi.BusinessObjectType == "Document" && docIds.Contains(wi.BusinessObjectId));

        var earliestInstanceStatus = await instancesQuery
            .Where(wi => !instancesQuery.Any(other =>
                other.BusinessObjectId == wi.BusinessObjectId && other.StartDate < wi.StartDate))
            .Select(wi => new { DocumentId = wi.BusinessObjectId, wi.Status })
            .ToDictionaryAsync(x => x.DocumentId, x => x.Status);

        foreach (var d in docs)
        {
            d.RevisionCount = revisionCounts.GetValueOrDefault(d.DocumentId, 0);
            d.RejectionCount = rejectionCounts.GetValueOrDefault(d.DocumentId, 0);
            d.FirstPassApproved = earliestInstanceStatus.TryGetValue(d.DocumentId, out var status)
                ? status == "Completed"
                : (bool?)null;
        }

        return minRevisionCount.HasValue
            ? docs.Where(d => d.RevisionCount >= minRevisionCount.Value).ToList()
            : docs;
    }

    // طبق ممیزی مقیاس‌پذیری (P1 - Document Detail Query): بازرسی SQL واقعی (ToQueryString) این
    // Query ثابت کرد سه Collection خواهر-برادر (Attachments مستقیم + Revisions به‌صورت Subquery
    // + Workflows به‌صورت Subquery) روی همون ردیف والد Join می‌شوند - یعنی SQL Server واقعاً
    // ضرب دکارتی برمی‌گرداند (Attachments × Revisions × Workflows)، نه جمع. با داده‌ی واقعی
    // PEMSDB: بدترین سند موجود (DocumentId=24382) دقیقاً ۲۶ Revision × ۷۶ Workflow = ۱۹۷۶ ردیف
    // خام برای یک سند برمی‌گرداند (به‌جای ۱۰۳ شیء واقعی) - میانگین سیستم ≈ ۲٫۷ Revision × ۸٫۱
    // Workflow ≈ ۱٫۸ برابر اضافه‌بار. AsSplitQuery (راهکار رسمی مستندات EF Core برای دقیقاً همین
    // الگو - چند Include از نوع Collection روی یک ریشه) این ضرب را با N پرس‌وجوی SQL جدا (هر
    // Collection جدا) به جمع تبدیل می‌کند - شکل شیء برگشتی (EngineeringDocument کامل، برای
    // مصرف‌کننده‌های ویرایش/تایید) دست‌نخورده می‌ماند، فقط راهبرد اجرای SQL تغییر می‌کند.
    public async Task<EngineeringDocument?> GetByIdAsync(int id)
    {
        return await _context.EngineeringDocuments
            .AsSplitQuery()

            .Where(x => x.IsActive)

            .Include(x => x.Discipline)

            .Include(x => x.Project)

            .Include(x => x.Attachments)

            .Include(x => x.Equipment)

            .Include(x => x.Contract)

            .Include(x => x.FrozenByEmployee)

            .Include(x => x.UnfrozenByEmployee)


            .Include(x => x.Revisions)
                .ThenInclude(x => x.PreparedBy)

            .Include(x => x.Revisions)
                .ThenInclude(x => x.CheckedBy)

            .Include(x => x.Revisions)
                .ThenInclude(x => x.ApprovedBy)

            .Include(x => x.Revisions)
                .ThenInclude(x => x.Reviewer)

            .Include(x => x.Revisions)
                .ThenInclude(x => x.CreatedBy)

            .Include(x => x.Revisions)
                .ThenInclude(x => x.SupersededRevision)


            .Include(x => x.Workflows)
                .ThenInclude(x => x.ActionBy)


            .FirstOrDefaultAsync(
                x => x.DocumentId == id);
    }

    public async Task<string?> GetEmployeeSignaturePathAsync(int? employeeId)
    {
        if (!employeeId.HasValue) return null;

        return await _context.Employees
            .Where(e => e.EmployeeId == employeeId.Value)
            .Select(e => e.SignaturePath)
            .FirstOrDefaultAsync();
    }
}