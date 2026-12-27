using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-40: مدیریت الگوهای شماره‌گذاری اسناد تدارکات. تخصیص خود شماره در NumberingService است؛ این‌جا فقط الگو ذخیره، اعتبارسنجی
/// و پیش‌نمایش می‌شود (پیش‌نمایش شمارنده را مصرف نمی‌کند).
/// </summary>
public sealed class NumberingSchemeService(PEMSDbContext db, IDefinitionStore definitions, TimeProvider? clock = null) : INumberingSchemeService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>The document types that can be configured and the first pattern of each: <c>settings.numberingTypes</c> of the modules.</summary>
    private Task<IReadOnlyDictionary<string, string>> TypesAsync() => ModuleSettings.MapAsync(definitions, ModuleSettings.NumberingTypes);

    public async Task<IReadOnlyList<NumberingSchemeView>> GetAllAsync()
    {
        var schemes = await db.NumberingSchemes.AsNoTracking().ToListAsync();
        var result = new List<NumberingSchemeView>();
        foreach (var (type, pattern) in await TypesAsync())
        {
            var s = schemes.FirstOrDefault(x => x.DocumentType == type) ?? Default(type, pattern);
            result.Add(new NumberingSchemeView(type, s.Pattern, s.PadWidth, s.Calendar, s.ResetPeriod, s.IsActive, s.AllowManualEntry,
                s.NumberingSchemeId == 0 ? 0 : s.Version, s.RowVersion is { } rv ? Convert.ToBase64String(rv) : null,
                await PeekAsync(s, NumberingContext.Empty), s.ModifiedBy, s.ModifiedDate));
        }
        return result;
    }

    public async Task<string?> SaveAsync(NumberingSchemeInput input)
    {
        if (!(await TypesAsync()).ContainsKey(input.DocumentType)) return "Num_Err_DocumentType";
        var pattern = input.Pattern?.Trim() ?? "";
        if (NumberingPattern.Validate(pattern, input.PadWidth, input.Calendar, input.ResetPeriod) is { } error) return error;

        var scheme = await db.NumberingSchemes.FirstOrDefaultAsync(x => x.DocumentType == input.DocumentType);
        if (scheme == null)
        {
            scheme = new NumberingScheme { DocumentType = input.DocumentType, Version = 0 };
            db.NumberingSchemes.Add(scheme);
        }
        else if (!string.IsNullOrEmpty(input.RowVersion))
        {
            db.Entry(scheme).Property(x => x.RowVersion).OriginalValue = Convert.FromBase64String(input.RowVersion);
        }

        scheme.Pattern = pattern;
        scheme.PadWidth = input.PadWidth;
        scheme.Calendar = input.Calendar;
        scheme.ResetPeriod = input.ResetPeriod;
        scheme.IsActive = input.IsActive;
        scheme.AllowManualEntry = input.AllowManualEntry;
        scheme.Version += 1;
        scheme.ModifiedDate = _clock.GetLocalNow().LocalDateTime;

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return "Num_Err_Concurrency"; }
        return null;
    }

    public (string? Number, string? Error) Preview(NumberingSchemeInput input, NumberingContext context)
    {
        var pattern = input.Pattern?.Trim() ?? "";
        if (NumberingPattern.Validate(pattern, input.PadWidth, input.Calendar, input.ResetPeriod) is { } error) return (null, error);
        var scheme = new NumberingScheme { DocumentType = input.DocumentType, Pattern = pattern, PadWidth = input.PadWidth, Calendar = input.Calendar,
            ResetPeriod = input.ResetPeriod };
        return (NumberingPattern.Format(scheme, _clock.GetLocalNow().LocalDateTime, context, 1), null);
    }

    /// <summary>The number the next document would get, without consuming it (codes shown as X when the pattern uses them).</summary>
    private async Task<string> PeekAsync(NumberingScheme scheme, NumberingContext context)
    {
        var now = _clock.GetLocalNow().LocalDateTime;
        var scope = NumberingPattern.ScopeKey(scheme, now, context);
        var current = await db.NumberingSequences.AsNoTracking()
            .Where(x => x.DocumentType == scheme.DocumentType && x.ScopeKey == scope).Select(x => (int?)x.CurrentValue).FirstOrDefaultAsync() ?? 0;
        return NumberingPattern.Format(scheme, now, context, current + 1);
    }

    private static NumberingScheme Default(string documentType, string pattern) => new()
    {
        DocumentType = documentType,
        Pattern = pattern,
        PadWidth = 4,
        Calendar = NumberingCalendars.Jalali,
        ResetPeriod = NumberingResetPeriods.Yearly,
        IsActive = false,
        AllowManualEntry = false,
    };
}
