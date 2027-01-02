using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>What the operator chooses for a licence on the page Issue. For a known installation it begins with what its last licence said.</summary>
public sealed class LicenceForm
{
    public string? CustomerRef { get; set; }
    public string? NewClient { get; set; }
    public string? Site { get; set; }
    public bool Test { get; set; }
    public string Type { get; set; } = LicenseTypes.Lifetime;
    public string? NotAfter { get; set; }
    public bool AllModules { get; set; }
    public List<string> Modules { get; set; } = [];
    public string? OtherModules { get; set; }
    public string? Edition { get; set; }
    public int? Sites { get; set; }
    public string? NotBefore { get; set; }
    public string? UpdatesUntil { get; set; }
    public string? ModuleUpdates { get; set; }
    public List<string> Deployment { get; set; } = [];
    public string? Note { get; set; }
    public string? KeyId { get; set; }

    public static LicenceForm For(RequestPayload request, LedgerRow? last, string? site)
    {
        var modules = last is null ? ["*"] : Split(last.Modules);
        return new()
        {
            CustomerRef = request.Customer.CustomerRef, Site = site, Test = last?.Test ?? false, Type = last?.Type ?? LicenseTypes.Lifetime,
            AllModules = modules.Contains("*"), Modules = modules.Where(m => ModuleName.All.Any(known => known.Name == m)).ToList(),
            OtherModules = string.Join(", ", modules.Where(m => m != "*" && ModuleName.All.All(known => known.Name != m))), Edition = last?.Edition ?? "Standard",
            Deployment = [request.Fingerprint.Virtualization switch { "none" => "physical", "container" => "container", _ => "vm" }],
        };
    }

    /// <exception cref="FormatException">A day that is no Jalali date, or no client.</exception>
    public IssueOptions ToOptions(DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(CustomerRef + NewClient)) throw new FormatException("Choose the client, or name a new one.");
        var limits = new Dictionary<string, int>();
        if (Sites is { } sites) limits["sites"] = sites;
        return new(Edition?.Trim() ?? "", AllModules ? ["*"] : Modules.Union(Split(OtherModules)).ToList(), limits, Type, Day(NotBefore, end: false) ?? now,
            Day(NotAfter, end: true), Day(UpdatesUntil, end: true), Deployment, Note, CustomerRef, Split(ModuleUpdates).Select(UpdatesOf).ToList(), Test);
    }

    private static ModuleUpdates UpdatesOf(string text)
    {
        var parts = text.Split('=', 2, StringSplitOptions.TrimEntries);
        return new(parts[0], Day(parts.ElementAtOrDefault(1), end: true) ?? throw new FormatException($"'{parts[0]}' has no day."));
    }

    private static List<string> Split(string? text)
        => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static DateTimeOffset? Day(string? text, bool end)
        => string.IsNullOrWhiteSpace(text) ? null
            : !LicenseDates.TryParseJalali(text, out var y, out var m, out var d) ? throw new FormatException($"'{text}' is not a Jalali date (yyyy/mm/dd).")
            : end ? LicenseDates.EndOfJalaliDayUtc(y, m, d) : LicenseDates.StartOfJalaliDayUtc(y, m, d);
}
