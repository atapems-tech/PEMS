using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The organization chart: the element carries the addresses and the texts, pems-org-chart.js reads and draws. Its rows come from a data source (Rows), or are
// made from a nested tree of groups, teams and positions (TreeUrl, narrowed by ?disciplineId=, with its choices from DisciplinesUrl).

/// <summary>The texts of the organization chart (inputs, ADR-0008); the defaults are the platform's two languages.</summary>
public sealed record OrgChartTexts
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    public TranslatableText Empty { get; init; } = T(
        "No maintenance organization has been configured yet.", "هیچ ساختار سازمانی تعمیرونگهداری هنوز پیکربندی نشده.");
    public TranslatableText Error { get; init; } = T(
        "Loading the organization chart failed. Try again.", "بارگذاری نمودار سازمانی با خطا مواجه شد. دوباره تلاش کنید.");
    /// <summary>The node above the first ones.</summary>
    public TranslatableText Root { get; init; } = T("Organization", "سازمان");
    public TranslatableText Vacant { get; init; } = T("Vacant", "خالی (Vacant)");
    public TranslatableText Positions { get; init; } = T("Positions", "سمت‌ها");
    public TranslatableText Members { get; init; } = T("Members", "اعضا");
    public TranslatableText ViewDetails { get; init; } = T("View team details", "مشاهده‌ی جزئیات تیم");
    public TranslatableText FilterEmpty { get; init; } = T("No position matches this filter.", "هیچ سمتی با این فیلتر وجود ندارد.");
    public TranslatableText NoDiscipline { get; init; } = T("No discipline found", "هیچ دیسیپلینی یافت نشد");
    public TranslatableText AllDisciplines { get; init; } = T("All disciplines", "همه‌ی دیسیپلین‌ها");
    public TranslatableText Back { get; init; } = T("Back to the teams", "بازگشت به تیم‌ها");
    public TranslatableText SearchDiscipline { get; init; } = T("Search discipline...", "جستجوی دیسیپلین...");
    public TranslatableText Discipline { get; init; } = T("Discipline", "دیسیپلین");
    public TranslatableText Toolbar { get; init; } = T("Organization chart tools", "ابزار نمودار سازمانی");
    public TranslatableText ExpandAll { get; init; } = T("Expand all", "باز کردن همه");
    public TranslatableText CollapseAll { get; init; } = T("Collapse all", "بستن همه");
    public TranslatableText ZoomOut { get; init; } = T("Zoom out", "کوچک‌نمایی");
    public TranslatableText ZoomIn { get; init; } = T("Zoom in", "بزرگ‌نمایی");
    public TranslatableText Fit { get; init; } = T("Fit to the page", "تناسب با صفحه");
    public TranslatableText SummaryTitle { get; init; } = T("Position occupancy", "خلاصه‌ی اشغال سمت‌ها");
    public TranslatableText ShowPositions { get; init; } = T("Show positions", "نمایش سمت‌ها");
    public TranslatableText All { get; init; } = T("All", "همه");
    public TranslatableText Filled { get; init; } = T("Filled", "تکمیل‌شده");
    public TranslatableText VacantShort { get; init; } = T("Vacant", "خالی");
    public TranslatableText TotalPositions { get; init; } = T("Total positions", "کل سمت‌ها");
    public TranslatableText Occupancy { get; init; } = T("Occupancy rate", "نرخ اشغال");
    public TranslatableText InactiveNote { get; init; } = T("Inactive positions are not counted.", "سمت‌های غیرفعال در شمارش نیامده‌اند.");
    public TranslatableText Loading { get; init; } = T("Loading the organization chart...", "در حال بارگذاری نمودار سازمانی...");
    public TranslatableText Retry { get; init; } = T("Try again", "تلاش دوباره");
    public TranslatableText ChartLabel { get; init; } = T("Maintenance organization chart", "نمودار سازمانی تعمیرونگهداری");
    public TranslatableText LegendTitle { get; init; } = T("Chart legend", "راهنمای نمودار");
    public TranslatableText Group { get; init; } = T("Maintenance group", "گروه نگهداری");
    public TranslatableText Team { get; init; } = T("Team", "تیم");
    public TranslatableText Shift { get; init; } = T("Shift / sub-team / unit", "شیفت / زیرتیم / واحد");
    public TranslatableText Occupied { get; init; } = T("Filled position", "سمت تکمیل‌شده");
    public TranslatableText VacantPosition { get; init; } = T("Vacant position", "سمت خالی");
    public TranslatableText NoSelection { get; init; } = T("Click a node to see its details.", "روی یک گره کلیک کنید تا جزئیاتش را ببینید.");
    public TranslatableText Search { get; init; } = T("Search chart...", "جستجو در نمودار...");
    public TranslatableText Layout { get; init; } = T("Layout", "چیدمان");
    public TranslatableText Compact { get; init; } = T("Compact layout", "چیدمان فشرده");
    public TranslatableText Fullscreen { get; init; } = T("Fullscreen", "تمام‌صفحه");
    public TranslatableText ExportImage { get; init; } = T("Export image", "خروجی تصویر");
    public TranslatableText ExportSvg { get; init; } = T("Export SVG", "خروجی SVG");
    public TranslatableText Top { get; init; } = T("Top to bottom", "از بالا به پایین");
    public TranslatableText Bottom { get; init; } = T("Bottom to top", "از پایین به بالا");
    public TranslatableText Left { get; init; } = T("Left to right", "از چپ به راست");
    public TranslatableText Right { get; init; } = T("Right to left", "از راست به چپ");
}

/// <summary>Inputs of <see cref="PemsOrgChart"/>.</summary>
public sealed record OrgChartOptions : FrameOptions
{
    /// <summary>The id of the element; none is written when it is left out, so a page may show several charts.</summary>
    public string? Id { get; init; }
    /// <summary>The address of the JSON tree (a file-host source, <c>?disciplineId=</c> narrows it). Not used when <see cref="Rows"/> is given.</summary>
    public string? TreeUrl { get; init; }
    /// <summary>The address of the list of disciplines as <c>[{ value, label }]</c>; without it the discipline filter has no choices.</summary>
    public string? DisciplinesUrl { get; init; }
    /// <summary>With <see cref="TreeUrl"/>: the page of a team; the chart adds <c>?teamId=</c>. Left out, a node has no link.</summary>
    public string? DetailsUrl { get; init; }
    /// <summary>The page the back link opens; left out, there is no back link.</summary>
    public string? BackUrl { get; init; }
    public OrgChartTexts Texts { get; init; } = new();
    /// <summary>Generic d3-org-chart presentation settings. They apply identically to tree and rows data.</summary>
    public OrgChartPresentation Presentation { get; init; } = new();
    /// <summary>The chart is drawn from the flat rows of a data source instead of the team tree;
    /// null keeps the team tree of <see cref="TreeUrl"/>.</summary>
    public OrgChartRows? Rows { get; init; }
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}

/// <summary>Read-only d3-org-chart settings exposed by the registered component, never by a page-specific script.</summary>
public sealed record OrgChartPresentation
{
    /// <summary><c>top</c>, <c>bottom</c>, <c>left</c>, or <c>right</c>.</summary>
    public string Layout { get; init; } = "top";
    public bool Compact { get; init; } = true;
    public int InitialExpandLevel { get; init; } = 2;
    public int PagingStep { get; init; } = 5;
    public int NodeWidth { get; init; } = 230;
    public int NodeHeight { get; init; } = 118;
    public int Duration { get; init; } = 350;
    public bool Search { get; init; } = true;
    public bool Fullscreen { get; init; } = true;
    public bool Export { get; init; } = true;
    public string ImageName { get; init; } = "organization-chart";
    public IReadOnlyList<OrgChartConnection> Connections { get; init; } = Array.Empty<OrgChartConnection>();
}

/// <summary>A read-only non-hierarchical d3-org-chart connection between two node identifiers.</summary>
public sealed record OrgChartConnection
{
    public required string From { get; init; }
    public required string To { get; init; }
    public string? Label { get; init; }
}

/// <summary>
/// A chart from the rows of a local data source (<c>/d/{key}</c>, at most 500 rows). <see cref="Id"/> and <see cref="Parent"/> name the row fields
/// that make the
/// tree (a row whose parent is empty or unknown stands under the root); a node shows <see cref="Title"/>, <see cref="Subtitle"/> (when that field is
/// named and empty,
/// the vacant badge: a position nobody holds) and <see cref="Badge"/>; a selected node links to <see cref="ItemUrl"/> (<c>{id}</c> replaced; a path
/// of this site).
/// The filter and the staffing summary are shown only when <see cref="Filter"/> and <see cref="Summary"/> name them; the legend belongs to the nested tree.
/// </summary>
public sealed record OrgChartRows
{
    public required string Url { get; init; }
    public string Id { get; init; } = "id";
    public string Parent { get; init; } = "parentId";
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Badge { get; init; }
    public string? ItemUrl { get; init; }
    /// <summary>The kind written on each node (e.g. Position); null writes none.</summary>
    public TranslatableText? Kind { get; init; }
    /// <summary>The row field the discipline-style filter narrows by (e.g. <c>discipline</c>). Its choices are the distinct values of the loaded rows,
    /// and a choice keeps the matching rows with their ancestors. Null or blank keeps the filter hidden.</summary>
    public string? Filter { get; init; }
    /// <summary>The staffing summary and its filled/vacant filter; null (or no <see cref="OrgChartRowsSummary.Vacant"/>) keeps them hidden.</summary>
    public OrgChartRowsSummary? Summary { get; init; }
}

/// <summary>
/// The staffing summary of a rows chart: the counted rows, each row id counted once, with the filled and vacant counts and the occupancy rate.
/// </summary>
public sealed record OrgChartRowsSummary
{
    /// <summary>The row field that is empty on a vacant row (a position nobody holds), e.g. <c>holder</c>.</summary>
    public required string Vacant { get; init; }
    /// <summary>The row field that is false on an inactive row, which is not counted; null counts every row.</summary>
    public string? Active { get; init; }
    /// <summary>The field values a counted row has (e.g. <c>{ "node-type": "Position" }</c>), so groups and teams are not counted; null counts every
    /// row.</summary>
    public IReadOnlyDictionary<string, string>? Where { get; init; }
}
