using PEMS.Domain.Common;

namespace PEMS.Application.Common;

/// <summary>SCRUM-1350: what the plan generation still asks of a strategy; the rules of a strategy are the rule set of the model maintenance.strategy.</summary>
public static class StrategyRules
{
    /// <summary>انواعی که پیامد ایمنی/محیط‌زیستی/پنهان را کنترل نمی‌کنند (JA1011: «بدون کار زمان‌بندی‌شده»).</summary>
    public static readonly string[] ReactiveTypes = { RcmCodes.StrategyType.RunToFailure, RcmCodes.StrategyType.Corrective };

    /// <summary>
    /// اولویت پیش‌فرض Work Order از ماتریس پیامد × بحرانی‌بودن:
    /// Safety/Environmental/Hidden → High، Operational → Medium، NonOperational → Low؛
    /// کلاس A یک پله بالاتر (حداکثر Critical).
    /// </summary>
    public static string DerivePriority(string? consequence, string? criticalityClass, bool isHiddenFailure = false)
    {
        var level = consequence switch
        {
            RcmCodes.Consequence.Safety or RcmCodes.Consequence.Environmental or RcmCodes.Consequence.Hidden => 3,
            RcmCodes.Consequence.Operational => 2,
            RcmCodes.Consequence.NonOperational => 1,
            _ => 2
        };
        if (isHiddenFailure) level = Math.Max(level, 3);
        if (criticalityClass == RcmCodes.Criticality.A) level++;
        return Math.Min(level, 4) switch
        {
            1 => RcmCodes.Priority.Low,
            2 => RcmCodes.Priority.Medium,
            3 => RcmCodes.Priority.High,
            _ => RcmCodes.Priority.Critical
        };
    }

    /// <summary>تبدیل مقدار قدیمی (متن فارسی/انگلیسی آزاد) به کد پایدار؛ Null اگر ناشناخته.</summary>
    public static string? NormalizeLegacyStrategyType(string? raw) => LegacyMaps.StrategyType(raw);
    public static string? NormalizeLegacyConsequence(string? raw) => LegacyMaps.Consequence(raw);
    public static string? NormalizeLegacyFrequency(string? raw) => LegacyMaps.Frequency(raw);
}

/// <summary>
/// نگاشت مقادیر ذخیره‌شده‌ی قدیمی (برچسب‌های فارسی/انگلیسی فرم‌های قبلی) به کدهای پایدار.
/// همین جدول در Data Migration (SQL) و در Import هم بازتولید می‌شود؛ منبع حقیقت یکی است.
/// </summary>
public static class LegacyMaps
{
    private static string Key(string? raw) =>
        new string((raw ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_' && c != '‌').ToArray()).ToLowerInvariant();

    private static readonly Dictionary<string, string> StrategyTypes = new()
    {
        ["preventive"] = RcmCodes.StrategyType.Preventive, ["پیشگیرانه"] = RcmCodes.StrategyType.Preventive, ["pm"] = RcmCodes.StrategyType.Preventive,
        ["predictive"] = RcmCodes.StrategyType.Predictive, ["پیشبینانه"] = RcmCodes.StrategyType.Predictive, ["پیشبینی"] = RcmCodes.StrategyType.Predictive, ["pdm"] = RcmCodes.StrategyType.Predictive,
        ["cbm"] = RcmCodes.StrategyType.Cbm, ["مبتنیبروضعیت"] = RcmCodes.StrategyType.Cbm, ["پایشوضعیت"] = RcmCodes.StrategyType.Cbm,
        ["corrective"] = RcmCodes.StrategyType.Corrective, ["اصلاحی"] = RcmCodes.StrategyType.Corrective, ["cm"] = RcmCodes.StrategyType.Corrective,
        ["runtofailure"] = RcmCodes.StrategyType.RunToFailure, ["rtf"] = RcmCodes.StrategyType.RunToFailure, ["اجراتاخرابی"] = RcmCodes.StrategyType.RunToFailure,
        ["failurefinding"] = RcmCodes.StrategyType.FailureFinding, ["redesign"] = RcmCodes.StrategyType.Redesign, ["بازطراحی"] = RcmCodes.StrategyType.Redesign
    };

    private static readonly Dictionary<string, string> Consequences = new()
    {
        ["safety"] = RcmCodes.Consequence.Safety, ["ایمنی"] = RcmCodes.Consequence.Safety,
        ["environmental"] = RcmCodes.Consequence.Environmental, ["environment"] = RcmCodes.Consequence.Environmental, ["زیستمحیطی"] = RcmCodes.Consequence.Environmental, ["محیطزیست"] = RcmCodes.Consequence.Environmental,
        ["operational"] = RcmCodes.Consequence.Operational, ["production"] = RcmCodes.Consequence.Operational, ["عملیاتی"] = RcmCodes.Consequence.Operational, ["تولیدی"] = RcmCodes.Consequence.Operational,
        ["economic"] = RcmCodes.Consequence.NonOperational, ["nonoperational"] = RcmCodes.Consequence.NonOperational, ["اقتصادی"] = RcmCodes.Consequence.NonOperational, ["غیرعملیاتی"] = RcmCodes.Consequence.NonOperational,
        ["hidden"] = RcmCodes.Consequence.Hidden, ["پنهان"] = RcmCodes.Consequence.Hidden
    };

    private static readonly Dictionary<string, string> Frequencies = new()
    {
        ["daily"] = RcmCodes.Frequency.Daily, ["روزانه"] = RcmCodes.Frequency.Daily,
        ["weekly"] = RcmCodes.Frequency.Weekly, ["هفتگی"] = RcmCodes.Frequency.Weekly,
        ["monthly"] = RcmCodes.Frequency.Monthly, ["ماهانه"] = RcmCodes.Frequency.Monthly, ["ماهیانه"] = RcmCodes.Frequency.Monthly,
        ["quarterly"] = RcmCodes.Frequency.Quarterly, ["سهماهه"] = RcmCodes.Frequency.Quarterly, ["فصلی"] = RcmCodes.Frequency.Quarterly,
        ["semiannual"] = RcmCodes.Frequency.SemiAnnual, ["ششماهه"] = RcmCodes.Frequency.SemiAnnual,
        ["yearly"] = RcmCodes.Frequency.Yearly, ["annual"] = RcmCodes.Frequency.Yearly, ["سالانه"] = RcmCodes.Frequency.Yearly, ["سالیانه"] = RcmCodes.Frequency.Yearly
    };

    public static string? StrategyType(string? raw) => StrategyTypes.TryGetValue(Key(raw), out var v) ? v : null;
    public static string? Consequence(string? raw) => Consequences.TryGetValue(Key(raw), out var v) ? v : null;
    public static string? Frequency(string? raw) => Frequencies.TryGetValue(Key(raw), out var v) ? v : null;

    public static IReadOnlyDictionary<string, string> StrategyTypeMap => StrategyTypes;
    public static IReadOnlyDictionary<string, string> ConsequenceMap => Consequences;
    public static IReadOnlyDictionary<string, string> FrequencyMap => Frequencies;
}

/// <summary>
/// سیاست زمان‌بندی NextDueDate (خالص و قابل تست):
/// Fixed   — لنگر روی سررسید قبلی، بدون «طوفان جبران» (فقط یک WO و پرش به اولین سررسید آینده).
/// Floating— از تاریخ تکمیل واقعی WO.
/// </summary>
public static class ScheduleCalculator
{
    public static DateTime NextFixedDue(DateTime? previousDue, int intervalDays, DateTime now)
    {
        var next = (previousDue ?? now).AddDays(intervalDays);
        if (next > now) return next;
        // عقب‌افتاده: پرش به اولین سررسید آینده روی همان شبکه‌ی تناوب (بدون ساخت WO برای هر دوره‌ی از دست‌رفته)
        var missed = (int)Math.Floor((now - next).TotalDays / intervalDays) + 1;
        return next.AddDays((double)missed * intervalDays);
    }

    public static DateTime NextFloatingDue(DateTime completionDate, int intervalDays) => completionDate.AddDays(intervalDays);
}
