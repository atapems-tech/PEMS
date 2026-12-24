using PEMS.Domain.Common;

namespace PEMS.Application.Common;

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
