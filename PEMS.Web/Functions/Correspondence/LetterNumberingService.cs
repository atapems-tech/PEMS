using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>
/// شماره‌گذاری نامه با قالب <c>[DEPT]-[YEAR]-[SEQ]</c> (مثلاً ENG-2026-00123) برای همه‌ی انواع نامه. DEPT کد دپارتمان ثبت‌کننده
/// است (در نبود دپارتمان: GEN). شمارنده‌ی هر (دپارتمان، سال) در LetterNumberSequence نگه‌داری می‌شود و با RowVersion افزایش می‌یابد:
/// دو ثبت هم‌زمان هرگز یک شماره نمی‌گیرند (در تعارض، ردیف شمارنده دوباره خوانده و افزایش داده می‌شود). قبلاً شماره = «تعداد نامه‌های
/// همان نوع و سال + ۱» بود که هم‌زمانی را تحمل نمی‌کرد و شمارنده‌ی هر دپارتمان نداشت.
/// </summary>
public class LetterNumberingService : ILetterNumberingService
{
    private const int MaxAttempts = 8;

    /// <summary>
    /// SCRUM-1250 (wave 2f): the platform counter of the department numbers, shared with the number pattern of the model correspondence.letter
    /// (<c>{counter:Letter:{user:department.Code:GEN}-{yyyy}:5}</c>): one sequence per (department code, year) whoever makes the number, the model's action or this service.
    /// </summary>
    public const string CounterType = "Letter";

    private readonly PEMSDbContext _context;
    private readonly INumberingService? _counters;

    /// <param name="counters">The platform counters (the application's own); without them (a test world) the department numbers keep their own table <c>LetterNumberSequences</c>.</param>
    public LetterNumberingService(PEMSDbContext context, INumberingService? counters = null)
    {
        _context = context;
        _counters = counters;
    }

    public async Task<string> GenerateNextNumberAsync(string letterType, int? projectId, int? departmentId = null)
    {
        var scope = await ResolveScopeAsync(departmentId);
        return _counters is null ? await AllocateAsync(scope, DateTime.Now.Year, 5) : await AllocateFromCountersAsync(_counters, scope, DateTime.Now.Year, 5);
    }

    private async Task<string> AllocateFromCountersAsync(INumberingService counters, string scope, int year, int digits)
    {
        var key = $"{scope}-{year}";
        var raised = false;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var candidate = Format(scope, year, await counters.GetNextValueAsync(CounterType, key), digits);
            // a number typed by hand (ManualNumber permission) or an old one may have it already: the counter is lifted once to the highest number there is (as AllocateAsync seeds its own), then the next one is taken
            if (!await _context.Letters.AnyAsync(l => l.LetterNumber == candidate)) return candidate;
            if (raised) continue;
            raised = true;
            await counters.RaiseValueAsync(CounterType, key, await ExistingMaxAsync(scope, year));
        }
        throw new InvalidOperationException("Could not allocate a unique letter number; please retry.");
    }

    public async Task<string> GenerateNextIncomingNumberAsync(int? projectId, DateTime receivedDate)
    {
        string? code = null;
        if (projectId.HasValue)
            code = await _context.Projects.Where(p => p.ProjectId == projectId.Value).Select(p => p.ProjectCode).FirstOrDefaultAsync();

        // شمارنده‌ی ورودی‌ها با دامنه‌ی «{PROJECT}-IN» و سال شمسی جدا از شمارنده‌ی نامه‌های دپارتمانی است
        var scope = SanitizeScope(code) + "-IN";
        return await AllocateAsync(scope, JalaliDate.Year(receivedDate), 4);
    }

    private async Task<string> AllocateAsync(string scope, int year, int digits)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var sequence = await _context.LetterNumberSequences.FirstOrDefaultAsync(s => s.Scope == scope && s.Year == year);
            if (sequence == null)
            {
                // اولین بار برای این (دامنه، سال): از بزرگ‌ترین شماره‌ی موجود با همین الگو ادامه می‌دهد، نه از صفر
                sequence = new LetterNumberSequence { Scope = scope, Year = year, LastValue = await ExistingMaxAsync(scope, year) };
                _context.LetterNumberSequences.Add(sequence);
            }

            sequence.LastValue++;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // تعارض هم‌زمانی (RowVersion) یا ساخت هم‌زمان اولین ردیف: فقط ردیف شمارنده را رها می‌کند (نه کل ChangeTracker که تغییرات
                // در انتظار فراخواننده را هم می‌برد) و دوباره می‌خواند.
                _context.Entry(sequence).State = EntityState.Detached;
                continue;
            }

            var candidate = Format(scope, year, sequence.LastValue, digits);

            // شماره‌ی دستی (مجوز ManualNumber) یا داده‌ی قدیمی ممکن است همین شماره را داشته باشد؛ به شماره‌ی بعدی می‌رود
            if (!await _context.Letters.AnyAsync(l => l.LetterNumber == candidate))
                return candidate;
        }

        throw new InvalidOperationException("Could not allocate a unique letter number; please retry.");
    }

    public static string Format(string scope, int year, int sequence, int digits = 5)
        => $"{scope}-{year}-{sequence.ToString("D" + digits)}";

    /// <summary>کد دپارتمان تمیزشده برای پیشوند شماره: فقط حروف/ارقام لاتین بزرگ، حداکثر ۱۰ نویسه؛ خالی → GEN.</summary>
    public static string SanitizeScope(string? code)
    {
        var cleaned = Regex.Replace((code ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");
        if (cleaned.Length > 10) cleaned = cleaned[..10];
        return cleaned.Length == 0 ? "GEN" : cleaned;
    }

    private async Task<string> ResolveScopeAsync(int? departmentId)
    {
        if (!departmentId.HasValue) return "GEN";
        var code = await _context.Departments.Where(d => d.DepartmentId == departmentId.Value).Select(d => d.Code).FirstOrDefaultAsync();
        return SanitizeScope(code);
    }

    private async Task<int> ExistingMaxAsync(string scope, int year)
    {
        var prefix = $"{scope}-{year}-";
        var numbers = await _context.Letters.Where(l => l.LetterNumber.StartsWith(prefix)).Select(l => l.LetterNumber).ToListAsync();
        // the one rule of the counter's place (NumberTokens.CounterMax), shared with the model engine
        return NumberTokens.CounterMax(prefix + NumberTokens.CounterMark, numbers);
    }
}
