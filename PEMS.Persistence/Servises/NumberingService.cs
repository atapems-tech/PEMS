using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>
/// طبق CMMS Production Baseline v1 بند P0-04: افزایش شماره با یک UPDATE...OUTPUT اتمیک روی
/// دیتابیس انجام می‌شود - نه با خواندن Count() در حافظه و نوشتن دوباره (که چون EnableRetryOnFailure
/// روشن است، مثل الگوی موجود در MDRImportService.CommitBatchAsync داخل یک تراکنش صریح با
/// CreateExecutionStrategy اجرا می‌شود تا در صورت Retry، عملیات غیر-Idempotent دوبار اجرا نشود).
/// </summary>
public class NumberingService : INumberingService
{
    private static string T(string fa, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    private readonly PEMSDbContext _context;

    private sealed record Config(string Prefix, int PadWidth, bool IncludeScope);

    /// <summary>
    /// The next value of the counter <paramref name="documentType"/> inside <paramref name="scopeKey"/>. A counter is made on first use
    /// (its row appears in the counters table), so a definition's <c>{counter:type:scope}</c> token needs no entry in this file; the caller builds the text around the value.
    /// </summary>
    public async Task<int> GetNextValueAsync(string documentType, string scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) throw new ArgumentException("A scope key is required.", nameof(scopeKey));
        if (string.IsNullOrWhiteSpace(documentType)) throw new ArgumentException("A counter type is required.", nameof(documentType));
        return await NextValueAsync(documentType, scopeKey, new Config(Prefix(documentType), 1, true));
    }

    public async Task RaiseValueAsync(string documentType, string scopeKey, int floor)
        => await _context.Database.ExecuteSqlRawAsync(
            "UPDATE NumberingSequences SET CurrentValue = {0} WHERE DocumentType = {1} AND ScopeKey = {2} AND CurrentValue < {0}",
            floor, documentType, scopeKey);

    public NumberingService(PEMSDbContext context)
    {
        _context = context;
    }

    /// <summary>The column holds 20 letters.</summary>
    private static string Prefix(string documentType) => documentType.Length <= 20 ? documentType : documentType[..20];

    public async Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null)
    {
        var scheme = await ActiveSchemeAsync(documentType);
        var entered = enteredNumber?.Trim() ?? string.Empty;
        // بدون الگوی فعال همان رفتار قبلی می‌ماند: شماره‌ی تایپ‌شده (خالی‌اش را خود سرویس رد می‌کند، فرم هم آن را الزامی نشان می‌دهد)
        if (scheme == null)
            return entered;
        // الگوی فعال بدون اجازه‌ی ورود دستی: شماره‌ی تایپ‌شده (مثلاً از فرم قدیمی یا دست‌کاری درخواست) نادیده گرفته می‌شود
        if (entered.Length > 0 && scheme.AllowManualEntry)
            return entered;
        return await NextFromSchemeAsync(scheme, await ContextForAsync(projectId, disciplineId));
    }

    /// <summary>کدهای پروژه و دیسیپلین برای توکن‌های الگو.</summary>
    public async Task<NumberingContext> ContextForAsync(int? projectId, int? disciplineId)
    {
        var project = projectId is int p ? await _context.Projects.AsNoTracking().Where(x => x.ProjectId == p).Select(x => x.ProjectCode).FirstOrDefaultAsync() : null;
        var discipline = disciplineId is int d ? await _context.Disciplines.AsNoTracking().Where(x => x.DisciplineId == d).Select(x => x.Code).FirstOrDefaultAsync() : null;
        return new NumberingContext(project, discipline);
    }

    private Task<NumberingScheme?> ActiveSchemeAsync(string documentType) =>
        _context.NumberingSchemes.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentType == documentType && x.IsActive);

    /// <summary>
    /// شمارنده‌ی دامنه‌ی الگو را اتمیک بالا می‌برد و شماره را می‌سازد. اگر شماره‌ی ساخته‌شده از قبل در جدول خودِ سند هست (شماره‌ی دستی،
    /// واردشده یا قالب قدیمی هم‌شکل)، شماره‌ی بعدی گرفته می‌شود تا هرگز تکراری صادر نشود.
    /// </summary>
    private async Task<string> NextFromSchemeAsync(NumberingScheme scheme, NumberingContext context)
    {
        var now = DateTime.Now;
        var scope = NumberingPattern.ScopeKey(scheme, now, context);
        var config = new Config(Prefix(scheme.DocumentType), scheme.PadWidth, false);
        for (var attempt = 0; attempt < MaxSkips; attempt++)
        {
            var number = NumberingPattern.Format(scheme, now, context, await NextValueAsync(scheme.DocumentType, scope, config));
            if (!await NumberExistsAsync(scheme.DocumentType, number))
                return number;
        }
        throw new InvalidOperationException(T($"شماره‌گذاری {scheme.DocumentType}: پس از {MaxSkips} تلاش شماره‌ی آزاد پیدا نشد؛ الگو را بررسی کنید.", $"Numbering {scheme.DocumentType}: no free number was found after {MaxSkips} attempts; check the pattern."));
    }

    private const int MaxSkips = 500;

    /// <summary>آیا این شماره در جدول خودِ نوع سند ثبت شده است؟ (برای نوع‌های بدون جدول شناخته‌شده: خیر)</summary>
    private Task<bool> NumberExistsAsync(string documentType, string number) => documentType switch
    {
        "ProcurementPackage" => _context.ProcurementPackages.AnyAsync(x => x.PackageNumber == number),
        "MaterialRequisition" => _context.MaterialRequisitions.AnyAsync(x => x.MRNumber == number),
        "PurchaseOrder" => _context.PurchaseOrders.AnyAsync(x => x.PoNumber == number),
        "Contract" => _context.Contracts.AnyAsync(x => x.ContractNo == number),
        "Tender" => _context.Tenders.AnyAsync(x => x.TenderNumber == number),
        "Bid" => _context.Bids.AnyAsync(x => x.BidNumber == number),
        _ => Task.FromResult(false),
    };

    private async Task<int> NextValueAsync(string documentType, string scope, Config config)
    {
        int value;
        if (_context.Database.CurrentTransaction != null)
        {
            // A7 (بدون حفره): فراخوان یک تراکنش بازِ مشترک با ثبت خودِ سند دارد؛ افزایش شمارنده در همان تراکنش انجام می‌شود، پس اگر ثبت سند شکست بخورد
            // (Rollback) شماره هم برمی‌گردد و حفره‌ای ایجاد نمی‌شود. ردیف شمارنده تا Commit قفل می‌ماند، پس ثبت‌های هم‌زمان سریالی و بدون تکرار هستند.
            // (فراخوان باید خودش داخل CreateExecutionStrategy().ExecuteAsync باشد؛ اینجا Retry/Commit نمی‌کنیم.)
            value = await IncrementAsync(documentType, scope, config, ambient: true);
        }
        else
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            value = await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var next = await IncrementAsync(documentType, scope, config);
                    await transaction.CommitAsync();
                    return next;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            });
        }
        return value;
    }

    private async Task<int> IncrementAsync(string documentType, string scope, Config config, bool ambient = false)
    {
        const int maxAttempts = 3;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var updated = await _context.Database.SqlQueryRaw<int>(
                "UPDATE NumberingSequences SET CurrentValue = CurrentValue + 1 " +
                "OUTPUT INSERTED.CurrentValue " +
                "WHERE DocumentType = {0} AND ScopeKey = {1}",
                documentType, scope).ToListAsync();

            if (updated.Count > 0)
                return updated[0];

            // ردیف هنوز برای این (DocumentType, ScopeKey) ساخته نشده - اولین استفاده.
            try
            {
                _context.NumberingSequences.Add(new NumberingSequence
                {
                    DocumentType = documentType,
                    ScopeKey = scope,
                    CurrentValue = 1,
                    Prefix = config.Prefix,
                    PadWidth = config.PadWidth,
                    IncludeScopeInFormat = config.IncludeScope,
                    CreatedDate = DateTime.Now
                });

                await _context.SaveChangesAsync();
                return 1;
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex) && attempt < maxAttempts && !ambient)
            {
                // هم‌زمان یک درخواست دیگر همین ردیف را ساخت؛ دور بعد UPDATE موفق می‌شود.
                // (در تراکنش مشترک فراخوان، Clear() موجودیت‌های فراخوان را هم می‌پراند؛ آنجا خطا بالا می‌رود و فراخوان کل تراکنش را دوباره اجرا می‌کند.)
                _context.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException(T($"شماره‌گذاری برای {documentType}/{scope} پس از {maxAttempts} تلاش ناموفق بود.", $"Numbering for {documentType}/{scope} failed after {maxAttempts} attempts."));
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }
}
