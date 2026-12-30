using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// A chart of rows that stand under each other: the element carries the addresses and the texts, pems-org-chart.js reads and draws. The rows come from a list
// (Rows) or from a nested tree whose levels the definition describes (Tree).

/// <summary>The texts of the organization chart (inputs, ADR-0008); the defaults are the platform's two languages.</summary>
public sealed record OrgChartTexts
{
    public TranslatableText Empty { get; init; } = DefaultTexts.Text("ui.orgChart.empty");
    public TranslatableText Error { get; init; } = DefaultTexts.Text("ui.orgChart.error");
    /// <summary>The node above the first ones.</summary>
    public TranslatableText Root { get; init; } = DefaultTexts.Text("ui.orgChart.root");
    public TranslatableText Vacant { get; init; } = DefaultTexts.Text("ui.orgChart.vacant");
    public TranslatableText ViewDetails { get; init; } = DefaultTexts.Text("ui.orgChart.viewDetails");
    public TranslatableText FilterEmpty { get; init; } = DefaultTexts.Text("ui.orgChart.filterEmpty");
    /// <summary>Tells that only the first {0} of {1} rows are drawn.</summary>
    public TranslatableText Limited { get; init; } = DefaultTexts.Text("ui.view.limited");
    public TranslatableText FilterAll { get; init; } = DefaultTexts.Text("ui.orgChart.filterAll");
    public TranslatableText Back { get; init; } = DefaultTexts.Text("ui.orgChart.back");
    public TranslatableText FilterSearch { get; init; } = DefaultTexts.Text("ui.orgChart.filterSearch");
    public TranslatableText Filter { get; init; } = DefaultTexts.Text("ui.orgChart.filter");
    public TranslatableText Toolbar { get; init; } = DefaultTexts.Text("ui.orgChart.toolbar");
    public TranslatableText ExpandAll { get; init; } = DefaultTexts.Text("ui.orgChart.expandAll");
    public TranslatableText CollapseAll { get; init; } = DefaultTexts.Text("ui.orgChart.collapseAll");
    public TranslatableText ZoomOut { get; init; } = DefaultTexts.Text("ui.orgChart.zoomOut");
    public TranslatableText ZoomIn { get; init; } = DefaultTexts.Text("ui.orgChart.zoomIn");
    public TranslatableText Fit { get; init; } = DefaultTexts.Text("ui.orgChart.fit");
    public TranslatableText SummaryTitle { get; init; } = DefaultTexts.Text("ui.orgChart.summaryTitle");
    public TranslatableText ShowPositions { get; init; } = DefaultTexts.Text("ui.orgChart.showPositions");
    public TranslatableText All { get; init; } = DefaultTexts.Text("ui.orgChart.all");
    public TranslatableText Filled { get; init; } = DefaultTexts.Text("ui.orgChart.filled");
    public TranslatableText VacantShort { get; init; } = DefaultTexts.Text("ui.orgChart.vacantShort");
    public TranslatableText TotalPositions { get; init; } = DefaultTexts.Text("ui.orgChart.totalPositions");
    public TranslatableText Occupancy { get; init; } = DefaultTexts.Text("ui.orgChart.occupancy");
    public TranslatableText InactiveNote { get; init; } = DefaultTexts.Text("ui.orgChart.inactiveNote");
    public TranslatableText Loading { get; init; } = DefaultTexts.Text("ui.orgChart.loading");
    public TranslatableText Retry { get; init; } = DefaultTexts.Text("ui.orgChart.retry");
    public TranslatableText ChartLabel { get; init; } = DefaultTexts.Text("ui.orgChart.chartLabel");
    public TranslatableText LegendTitle { get; init; } = DefaultTexts.Text("ui.orgChart.legendTitle");
    public TranslatableText NoSelection { get; init; } = DefaultTexts.Text("ui.orgChart.noSelection");
    public TranslatableText Search { get; init; } = DefaultTexts.Text("ui.orgChart.search");
    public TranslatableText Layout { get; init; } = DefaultTexts.Text("ui.orgChart.layout");
    public TranslatableText Compact { get; init; } = DefaultTexts.Text("ui.orgChart.compact");
    public TranslatableText Fullscreen { get; init; } = DefaultTexts.Text("ui.orgChart.fullscreen");
    public TranslatableText ExportImage { get; init; } = DefaultTexts.Text("ui.orgChart.exportImage");
    public TranslatableText ExportSvg { get; init; } = DefaultTexts.Text("ui.orgChart.exportSvg");
    public TranslatableText Top { get; init; } = DefaultTexts.Text("ui.orgChart.top");
    public TranslatableText Bottom { get; init; } = DefaultTexts.Text("ui.orgChart.bottom");
    public TranslatableText Left { get; init; } = DefaultTexts.Text("ui.orgChart.left");
    public TranslatableText Right { get; init; } = DefaultTexts.Text("ui.orgChart.right");
}

/// <summary>Inputs of <see cref="PemsOrgChart"/>.</summary>
public sealed record OrgChartOptions : FrameOptions
{
    /// <summary>The id of the element; none is written when it is left out, so a page may show several charts.</summary>
    public string? Id { get; init; }
    /// <summary>The page the back link opens; left out, there is no back link.</summary>
    public string? BackUrl { get; init; }
    public OrgChartTexts Texts { get; init; } = new();
    /// <summary>The rows of a data source, each naming its parent. It comes before <see cref="Tree"/>.</summary>
    public OrgChartRows? Rows { get; init; }
    /// <summary>A nested tree of any levels.</summary>
    public OrgChartTree? Tree { get; init; }
    /// <summary>What the kinds of the nodes mean, under the chart; null shows no legend.</summary>
    public IReadOnlyList<OrgChartKind>? Legend { get; init; }
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}

/// <summary>
/// A chart from the rows of a local data source (<c>/d/{key}</c>, at most 5000 rows). <see cref="Id"/> and <see cref="Parent"/> name the row fields
/// that make the
/// tree (a row whose parent is empty or unknown stands under the root); a node shows <see cref="Title"/>, <see cref="Subtitle"/> (when that field is
/// named and empty,
/// the vacant badge: a position nobody holds) and <see cref="Badge"/>; a selected node links to <see cref="ItemUrl"/> (<c>{id}</c> replaced; a path
/// of this site).
/// The filter and the staffing summary are shown only when <see cref="Filter"/> and <see cref="Summary"/> name them.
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

/// <summary>Whether somebody holds a node.</summary>
public enum OrgChartState { Filled, Vacant }

/// <summary>A line of the legend. The colour of a kind is its place among the lines without a state (three colours, then again from the first); a held and a
/// vacant node have their own.</summary>
public sealed record OrgChartKind
{
    public required string Kind { get; init; }
    /// <summary>More kinds the line stands for: they have its colour.</summary>
    public IReadOnlyList<string>? Also { get; init; }
    /// <summary>The line stands for the filled or the vacant nodes of the kind.</summary>
    public OrgChartState? State { get; init; }
    public required TranslatableText Label { get; init; }
}

/// <summary>A nested tree from a file-host source: a list of rows whose fields hold the rows under them.</summary>
public sealed record OrgChartTree
{
    public required string Url { get; init; }
    /// <summary>The level of the rows of the source itself.</summary>
    public required string First { get; init; }
    public required IReadOnlyDictionary<string, OrgChartLevel> Levels { get; init; }
    /// <summary>The choices the source is narrowed by; null hides the filter.</summary>
    public OrgChartChoices? Filter { get; init; }
}

/// <summary>What a row of one level shows and which of its fields hold more rows. In <see cref="Badge"/> and <see cref="ItemUrl"/> <c>{field}</c> is a value
/// of the row.</summary>
public sealed record OrgChartLevel
{
    /// <summary>The field of the id. A row that stands in several places is counted once in the summary.</summary>
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public TranslatableText? Badge { get; init; }
    public required string Kind { get; init; }
    /// <summary>The field that gives the kind of a row; empty in the row, the kind is <see cref="Kind"/>.</summary>
    public string? KindField { get; init; }
    /// <summary>The field that is true on a vacant row. The rows of this level are the ones the summary counts, each filled or
    /// vacant.</summary>
    public string? Vacant { get; init; }
    /// <summary>The field that is false on a row the summary does not count.</summary>
    public string? Active { get; init; }
    /// <summary>The page of a row; a row without one of its values has no link.</summary>
    public string? ItemUrl { get; init; }
    /// <summary>The fields that hold more rows, each with the level of these.</summary>
    public IReadOnlyDictionary<string, string>? Lists { get; init; }
}

/// <summary>Choices as <c>[{ value, label }]</c>; the chosen value is asked of the tree as <see cref="Parameter"/>.</summary>
public sealed record OrgChartChoices
{
    public required string Url { get; init; }
    public required string Parameter { get; init; }
}
