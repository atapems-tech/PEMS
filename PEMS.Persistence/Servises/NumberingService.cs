using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>افزایش شماره با یک UPDATE...OUTPUT اتمیک روی دیتابیس انجام می‌شود - نه با خواندن Count() در حافظه و نوشتن دوباره (که چون EnableRetryOnFailure
/// روشن است، مثل الگوی موجود در MDRImportService.CommitBatchAsync داخل یک تراکنش صریح با CreateExecutionStrategy اجرا می‌شود تا در صورت Retry، عملیات
/// غیر-Idempotent دوبار اجرا نشود).</summary>
public class NumberingService : INumberingService
{
    private readonly PEMSDbContext _context;

    private sealed record Config(string Prefix, int PadWidth, bool IncludeScope);

    /// <summary>
    /// The next value of the counter <paramref name="documentType"/> inside <paramref name="scopeKey"/>. A counter is made on first use
    /// (its row appears in the counters table), so a definition's <c>{counter:type:scope}</c> token needs no entry in this file; the caller builds the text
    /// around the value.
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

    public async Task<NextNumber?> NextNumberAsync(string documentType)
    {
        if (await ActiveSchemeAsync(documentType) is not { } scheme) return null;
        var now = Clock.Now;
        if (scheme.Pattern.Contains(NumberingPattern.Project) || scheme.Pattern.Contains(NumberingPattern.Discipline))
            return new NextNumber(NumberingPattern.Shape(scheme, now), scheme.AllowManualEntry);
        var scope = NumberingPattern.ScopeKey(scheme, now, NumberingContext.Empty);
        var last = await _context.NumberingSequences.AsNoTracking().Where(x => x.DocumentType == documentType && x.ScopeKey == scope)
            .Select(x => (int?)x.CurrentValue).FirstOrDefaultAsync() ?? 0;
        return new NextNumber(NumberingPattern.Format(scheme, now, NumberingContext.Empty, last + 1), scheme.AllowManualEntry);
    }

    /// <summary>کدهای پروژه و دیسیپلین برای توکن‌های الگو.</summary>
    public async Task<NumberingContext> ContextForAsync(int? projectId, int? disciplineId)
    {
        var project = projectId is int p ? await _context.Projects.AsNoTracking().Where(x => x.ProjectId == p).Select(x => x.ProjectCode)
            .FirstOrDefaultAsync() : null;
        var discipline = disciplineId is int d ? await _context.Disciplines.AsNoTracking().Where(x => x.DisciplineId == d).Select(x => x.Code)
            .FirstOrDefaultAsync() : null;
        return new NumberingContext(project, discipline);
    }

    private Task<NumberingScheme?> ActiveSchemeAsync(string documentType) =>
        _context.NumberingSchemes.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentType == documentType && x.IsActive);

    /// <summary>Raises the counter of the scheme's scope and builds the number. Whether a record already has it is asked by the caller, who knows the model
    /// (<c>RecordNumbers.NextFreeAsync</c>).</summary>
    private async Task<string> NextFromSchemeAsync(NumberingScheme scheme, NumberingContext context)
    {
        var now = Clock.Now;
        var config = new Config(Prefix(scheme.DocumentType), scheme.PadWidth, false);
        return NumberingPattern.Format(scheme, now, context, await NextValueAsync(scheme.DocumentType,
            NumberingPattern.ScopeKey(scheme, now, context), config));
    }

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

            try
            {
                _context.NumberingSequences.Add(new NumberingSequence
                {
                    DocumentType = documentType,
                    ScopeKey = scope,
                    CurrentValue = 1,
                    Prefix = config.Prefix,
                    PadWidth = config.PadWidth,
                    IncludeScopeInFormat = config.IncludeScope
                });

                await _context.SaveChangesAsync();
                return 1;
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex) && attempt < maxAttempts && !ambient)
            {
                _context.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException(
            Say("numbering.numberingFailedAfterAttempts", documentType, scope, maxAttempts));
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }
}
