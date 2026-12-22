using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// طبق بخش M ممیزی: هم‌الگو با EngineeringDocumentRepository.FreezeAsync/UnfreezeAsync (بررسی
/// سرور-محور واقعی داخل خودِ متد، نه فقط پنهان‌کردن دکمه در View) - با این تفاوت که Hold
/// تاریخچه‌ی چندچرخه‌ای کامل در DocumentHold نگه می‌دارد، نه فقط آخرین وضعیت.
/// </summary>
public class DocumentHoldService : IDocumentHoldService
{
    private const string Model = "vdr.hold-cycle";   // SCRUM-1250 (wave 2g): the hold rows are the model, its table is the one the entity had
    private readonly PEMSDbContext _context;
    private readonly IRecordRows _rows;
    private readonly IRecordCreator _creator;

    public DocumentHoldService(PEMSDbContext context, IRecordRows rows, IRecordCreator creator)
    {
        _context = context;
        _rows = rows;
        _creator = creator;
    }

    private static int? Id(object? value) => value is null ? null : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);

    public async Task PlaceHoldAsync(int documentId, string reason, int? responsibleDisciplineId, int? actorEmployeeId)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new InvalidOperationException("دلیل Hold الزامی است.");

        var document = await _context.Documents.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document == null)
            throw new InvalidOperationException("مدرک یافت نشد.");

        // طبق بخش ۱۴-۱۵ (چه چیزی می‌تواند وارد Hold شود): مدرک منجمد یا صادرشده دیگر «در حال
        // پیشرفت» نیست - این‌ها حالت‌های نهایی/قفل‌شده‌اند، Hold برای سند در جریان کار معنا دارد
        if (document.IsFrozen)
            throw new InvalidOperationException($"مدرک {document.DocumentNo} منجمد (Frozen) است - Hold روی مدرک منجمد بی‌معناست.");

        if (document.Status == "Issued")
            throw new InvalidOperationException($"مدرک {document.DocumentNo} صادر شده (Issued) است - برای اصلاح، رویژن جدید بسازید نه Hold.");

        if (document.IsOnHold)
            throw new InvalidOperationException($"مدرک {document.DocumentNo} از قبل در وضعیت Hold است.");

        // the hold row and the flag are one write: a failed save leaves neither
        await RecordTransaction.RunAsync(_context, async () =>
        {
            var created = await _creator.CreateAsync(Model, new Dictionary<string, object?>
            {
                ["document"] = documentId, ["reason"] = reason, ["hold-by"] = actorEmployeeId, ["responsible-discipline"] = responsibleDisciplineId,
            });
            if (created.Id is null) throw new InvalidOperationException(created.Refusal ?? "The hold was not written.");

            document.IsOnHold = true;
            document.ModifiedDate = DateTime.Now;

            await SaveWithConcurrencyCheckAsync();
            return true;
        }, ok => ok, default);
    }

    public async Task ReleaseHoldAsync(int documentId, string releaseReason, int? actorEmployeeId)
    {
        var document = await _context.Documents.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document == null)
            throw new InvalidOperationException("مدرک یافت نشد.");

        if (!document.IsOnHold)
            throw new InvalidOperationException($"مدرک {document.DocumentNo} در وضعیت Hold نیست.");

        var openHold = (await _rows.RowsAsync(Model, [], new JsonObject { ["document"] = documentId, ["release-date"] = new JsonObject { ["null"] = true } }, "-created-at", 1)).FirstOrDefault();

        if (openHold == null)
            throw new InvalidOperationException("رکورد Hold باز برای این مدرک یافت نشد.");

        // the release and the flag are one write: a failed save leaves the hold open and the flag on, so the release can be tried again
        await RecordTransaction.RunAsync(_context, async () =>
        {
            var refusal = await _rows.UpdateAsync(Model, Id(openHold["id"])!.Value, new Dictionary<string, object?>
            {
                ["release-date"] = DateTime.Now, ["release-by"] = actorEmployeeId, ["release-reason"] = releaseReason,
            });
            if (refusal is not null) throw new InvalidOperationException(refusal);

            document.IsOnHold = false;
            document.ModifiedDate = DateTime.Now;

            await SaveWithConcurrencyCheckAsync();
            return true;
        }, ok => ok, default);
    }

    public async Task<List<DocumentHoldDto>> GetHistoryAsync(int documentId)
    {
        var holds = await _rows.RowsAsync(Model, ["reason", "created-at", "hold-by", "responsible-discipline", "release-date", "release-by", "release-reason"], new JsonObject { ["document"] = documentId }, "-created-at");
        var employeeIds = holds.SelectMany(h => new[] { Id(h["hold-by"]), Id(h["release-by"]) }).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var employees = await _context.Employees.AsNoTracking().Where(e => employeeIds.Contains(e.EmployeeId)).ToDictionaryAsync(e => e.EmployeeId, e => e.FirstName + " " + e.LastName);
        var disciplineIds = holds.Select(h => Id(h["responsible-discipline"])).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var disciplines = await _context.Disciplines.AsNoTracking().Where(d => disciplineIds.Contains(d.DisciplineId)).ToDictionaryAsync(d => d.DisciplineId, d => d.Name);
        string? Employee(object? id) => Id(id) is { } e && employees.TryGetValue(e, out var name) ? name : null;
        return holds.Select(h => new DocumentHoldDto
        {
            DocumentHoldId = Id(h["id"])!.Value,
            Reason = Convert.ToString(h["reason"]) ?? "",
            HoldDate = h["created-at"] as DateTime? ?? default,
            HoldByName = Employee(h["hold-by"]),
            ResponsibleDisciplineName = Id(h["responsible-discipline"]) is { } d && disciplines.TryGetValue(d, out var dn) ? dn : null,
            ReleaseDate = h["release-date"] as DateTime?,
            ReleaseByName = Employee(h["release-by"]),
            ReleaseReason = h["release-reason"] as string
        }).ToList();
    }

    private async Task SaveWithConcurrencyCheckAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InvalidOperationException(
                "این مدرک هم‌زمان توسط کاربر دیگری تغییر کرده است. لطفاً صفحه را رفرش کنید و دوباره تلاش کنید.");
        }
    }
}
