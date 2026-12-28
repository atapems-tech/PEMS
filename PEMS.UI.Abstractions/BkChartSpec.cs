using System.Text.Json;

// Moved from PEMS.Web (SCRUM-337 Chart C1) so the chart component of PEMS.UI can take it. The namespace is kept on purpose,
// so no page or controller has to change.
namespace PEMS.Web.Models;

/// <summary>
/// توصیف یک نمودار Bklit برای صفحه‌های گزارش و KPI. صفحه فقط «چه چیزی» را می‌گوید (نوع، برچسب‌ها، سری‌ها)؛ رسم با کامپوننت‌های Bklit در
/// frontend/dashboards انجام می‌شود (Views/Shared/_BkChart.cshtml عنصر میزبان را می‌سازد). جایگزین canvas + Chart.js درون‌صفحه‌ای قبلی.
/// </summary>
public sealed class BkChartSpec
{
    public const string Primary = "var(--pems-chart-primary, #3b82f6)";
    public const string Secondary = "var(--pems-chart-secondary, #a855f7)";
    public const string Tertiary = "var(--pems-chart-tertiary, #14b8a6)";
    public const string Positive = "var(--pems-chart-positive, #22c55e)";
    public const string Negative = "var(--pems-chart-negative, #ef4444)";
    public const string Warning = "var(--pems-chart-warning, #f59e0b)";
    public const string Neutral = "var(--pems-chart-neutral, #94a3b8)";
    public const string Accent = "var(--pems-chart-accent, #d98c2b)";

    // bar, hbar, donut, gauge, line
    public string Kind { get; init; } = "bar";
    public string AriaLabel { get; init; } = string.Empty;
    public string EmptyText { get; init; } = "—";
    public List<string> Labels { get; init; } = new();
    public List<BkSeries> Series { get; init; } = new();
    public bool Monthly { get; init; }
    public bool Stacked { get; init; }
    public List<string>? Colors { get; init; }
    public string? CenterLabel { get; init; }
    public double? Value { get; init; }
    public string? Unit { get; init; }
    public int? Decimals { get; init; }

    private static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

public sealed record BkSeries(string Name, List<double> Values, string? Color = null);
