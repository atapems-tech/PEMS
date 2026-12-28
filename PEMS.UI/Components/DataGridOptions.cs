using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-54 (#32): the enterprise data grid. The page (or a page definition) says which columns, which endpoint and which texts; the grid reads the
// rows from the endpoint one page at a
// time, shows only the rows in view (100,000 rows stay smooth), and offers sort, column filters, a column picker, pinning, density, selection with
// bulk actions, export and saved views.

/// <summary>One column of the grid. <see cref="Type"/> is text, number, date, datetime, bool, badge or icon; <see cref="Pinned"/> is start or end
/// (the side follows the reading direction).</summary>
public sealed record GridColumn
{
    public required string Key { get; init; }
    /// <summary>SCRUM-1247: left out, the standard header of the column (<see cref="DefaultTexts.ColumnHeader"/>: an actions column, a known key),
    /// else the key.</summary>
    public TranslatableText Header { get => _header ?? DefaultTexts.ColumnHeader(Key, Type) ?? DefaultTexts.Fallback(Key); init => _header = value; }
    private readonly TranslatableText? _header;
    public string Type { get; init; } = "text";
    public int Width { get; init; } = 140;
    public bool Sortable { get; init; } = true;
    public bool Filterable { get; init; } = true;
    public bool Hidden { get; init; }
    public string? Pinned { get; init; }
    /// <summary>start, center or end; empty: numbers end, the rest start.</summary>
    public string? Align { get; init; }
    /// <summary>SCRUM-835: a column with href shows its value as a link; {value} and {id} are replaced (a count that opens the filtered list), and
    /// {raw.field} by another value of the row (as in a row action; as the whole address only a path of this site).</summary>
    public string? Href { get; init; }
    /// <summary>For a column of type <c>actions</c>: the buttons of every row.</summary>
    public IReadOnlyList<GridRowAction> Actions { get; init; } = [];
    /// <summary>SCRUM-845: for a column of type <c>icon</c>: the Bootstrap icon class shown when the value is true (a star for a starred letter); the
    /// header is its tooltip.</summary>
    public string? Icon { get; init; }
    /// <summary>For a column of type <c>icon</c>: the icon shown when the value is false; empty shows nothing.</summary>
    public string? IconOff { get; init; }
    /// <summary>SCRUM-889: a row property shown under the value as a smaller second line (the project under a document title); empty draws the value
    /// alone.</summary>
    public string? SubtitleKey { get; init; }
    /// <summary>For a column of type <c>badge</c>: the tone by value (<c>Alert</c> to danger, <c>DueSoon</c> to warning); success, danger, warning,
    /// info, primary, accent or neutral.
    /// SCRUM-1417: a value without an entry is neutral, never guessed from its word.</summary>
    public IReadOnlyDictionary<string, string>? Tones { get; init; }
    /// <summary>SCRUM-1417: for a column of type <c>badge</c> that shows a translated text: the row property whose value picks the tone and the icon;
    /// empty = the value shown.</summary>
    public string? ToneField { get; init; }
    /// <summary>SCRUM-1249: optional map of cell value to Bootstrap icon class (e.g. Urgent -> bi-flag-fill).</summary>
    public IReadOnlyDictionary<string, string>? Icons { get; init; }
    /// <summary>SCRUM-1249: optional map of cell value to localized display label (en/fa).</summary>
    public IReadOnlyDictionary<string, TranslatableText>? Labels { get; init; }
    /// <summary>SCRUM-1249: when true, renders a deterministic colored initials circle beside the cell text.</summary>
    public bool ShowAvatar { get; init; }
    /// <summary>SCRUM-1249: for a column of type <c>icon</c>, the key of a <c>post</c> row action invoked on click.</summary>
    public string? Action { get; init; }
    /// <summary>SCRUM-1249: for a column of type <c>number</c>, suppresses zero values (renders an em dash instead).</summary>
    public bool HideZero { get; init; }
    /// <summary>SCRUM-1249: for a column of type <c>actions</c>, number of inline icon buttons shown before the overflow menu (default 1).</summary>
    public int InlineActions { get; init; } = 1;
    /// <summary>SCRUM-1249: for a column of type <c>actions</c>, dims inline icons until row hover or focus.</summary>
    public bool RevealOnHover { get; init; }
    /// <summary>SCRUM-1249: for a column of type <c>due-date</c>, optional boolean row field indicating the item is overdue.</summary>
    public string? OverdueField { get; init; }
    /// <summary>SCRUM-1385: the key the column had before: a layout or a view the user saved under it is kept for the column.</summary>
    public string? FormerKey { get; init; }
}

/// <summary>A button of the bulk bar: it posts the selected ids (or "all matching" with the query) as JSON to <see cref="Url"/>.</summary>
/// <summary>An action of a row (an "actions" column): a link (<c>get</c>, e.g. the edit form) or a post to an action (<c>post</c>, e.g.
/// <c>/a/department-toggle</c>); <c>{id}</c> in the url is the row id.</summary>
public sealed record GridRowAction
{
    public required string Key { get; init; }
    /// <summary>SCRUM-1247: left out, the standard label of the action key (<see cref="DefaultTexts.RowActionLabel"/>), else the key.</summary>
    public TranslatableText Label { get => _label ?? DefaultTexts.RowActionLabel(Key) ?? DefaultTexts.Fallback(Key); init => _label = value; }
    private readonly TranslatableText? _label;
    public required string Url { get; init; }
    /// <summary>get (a link, the default) or post (the id is posted; the answer is JSON; the grid reloads on success).</summary>
    public string Method { get; init; } = "get";
    public TranslatableText? Confirm { get; init; }
    /// <summary>primary, secondary, success, danger, warning.</summary>
    public string Tone { get; init; } = "secondary";
    /// <summary>An expression over <c>row</c> (the row as the grid has it): the action is shown only while it holds. The server decides again when
    /// the action runs.</summary>
    public string? ShowWhen { get; init; }
    /// <summary>SCRUM-1270: the permission of the action the button calls (<c>m.x.write</c>, <c>m.x.delete</c>): the page engine leaves the action
    /// out for a user without it. The server decides again when the action runs.</summary>
    public string? Permission { get; init; }
    /// <summary>A Bootstrap icon class (<c>bi-pencil</c>): the action is drawn as a compact icon button with the label as its tooltip. Empty: the
    /// standard icon of the action key (<see cref="DefaultTexts.RowActionIcon"/>), or the text.</summary>
    public string? Icon { get; init; }
    /// <summary>The heading over the action in the menu of a one-row strip; actions of one group stand together. Empty: a heading by the words of the
    /// action key, or none.</summary>
    public TranslatableText? Group { get; init; }
    /// <summary>Whether opening a row (a click, Enter) follows this link; the first shown one is followed. Empty: true for the keys view, details,
    /// open and show.</summary>
    public bool? OpensRow { get; init; }
    /// <summary>The page of the link opens in a dialog over the list. Empty: only the preview of a file does (the key <c>preview</c>).</summary>
    public bool InDialog { get; init; }
    /// <summary>SCRUM-845: more values a <c>post</c> action sends with the id, by field name (e.g. <c>{ "letterId": "{raw.letterId}",
    /// "letterRecipientId": "{id}" }</c>); <c>{id}</c> and <c>{raw.field}</c> are values of the row.</summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();
}

public sealed record GridBulkAction
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string Url { get; init; } = "";
    /// <summary>SCRUM-835: a form the selected ids are sent to (<c>?ids=1,2,3</c>) when the action needs a value the user picks; used instead of <see
    /// cref="Url"/>.</summary>
    public string? FormUrl { get; init; }
    public TranslatableText? Confirm { get; init; }
    public string Tone { get; init; } = "primary";
    /// <summary>SCRUM-1249: optional Bootstrap icon class for compact icon-button bulk bars (e.g. <c>bi-trash3</c>).</summary>
    public string? Icon { get; init; }
    /// <summary>SCRUM-1249: when true, places this bulk action inside the <c>More</c> dropdown of a bottom bulk bar.</summary>
    public bool Overflow { get; init; }
    /// <summary>SCRUM-1249: optional query-param visibility condition (<c>folder=Trash</c>, <c>folder!=Trash&amp;folder!=Archive</c>); hidden when it
    /// does not match.</summary>
    public string? WhenParam { get; init; }
}

/// <summary>
/// SCRUM-845: a keyboard shortcut of the grid (the baseline letters list keys). <see cref="Key"/> is the key as the browser names it (<c>j</c>,
/// <c>/</c>, <c>#</c>, <c>Enter</c>, <c>Escape</c>; letters ignore case).
/// It runs one of: <see cref="Action"/>, the key of a row action of the actions column, on the cursor row (its showWhen and confirm apply); <see
/// cref="Href"/>, a path of this site;
/// or <see cref="Command"/>: next, prev (move the cursor row), select (toggle its check box), open (its view/details/open action), search (focus the
/// quick search), density, clear (selection and cursor), help (the list of keys).
/// Keys are ignored while the user types in a field or a dialog is open.
/// </summary>
public sealed record GridKey
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string? Command { get; init; }
    public string? Action { get; init; }
    public string? Href { get; init; }
}

/// <summary>Every text of the grid is an input of the page (ADR-0008). <c>{0}</c> is replaced by a number.</summary>
public sealed record GridTexts
{
    public TranslatableText Search { get; init; } = TranslatableText.Of(("en", "Search"), ("fa", "جستجو"));
    public TranslatableText Columns { get; init; } = TranslatableText.Of(("en", "Columns"), ("fa", "ستون‌ها"));
    public TranslatableText Density { get; init; } = TranslatableText.Of(("en", "Density"), ("fa", "تراکم"));
    public TranslatableText Compact { get; init; } = TranslatableText.Of(("en", "Compact"), ("fa", "فشرده"));
    public TranslatableText Comfortable { get; init; } = TranslatableText.Of(("en", "Comfortable"), ("fa", "راحت"));
    public TranslatableText Export { get; init; } = TranslatableText.Of(("en", "Export"), ("fa", "خروجی"));
    public TranslatableText Views { get; init; } = TranslatableText.Of(("en", "Views"), ("fa", "نماها"));
    public TranslatableText SaveView { get; init; } = TranslatableText.Of(("en", "Save view"), ("fa", "ذخیره نما"));
    public TranslatableText ViewName { get; init; } = TranslatableText.Of(("en", "View name"), ("fa", "نام نما"));
    public TranslatableText Loading { get; init; } = TranslatableText.Of(("en", "Loading"), ("fa", "در حال بارگذاری"));
    public TranslatableText Empty { get; init; } = TranslatableText.Of(("en", "No rows"), ("fa", "ردیفی نیست"));
    public TranslatableText Error { get; init; } = TranslatableText.Of(("en", "Could not load"), ("fa", "بارگذاری نشد"));
    public TranslatableText Rows { get; init; } = TranslatableText.Of(("en", "{0} rows"), ("fa", "{0} ردیف"));
    public TranslatableText Selected { get; init; } = TranslatableText.Of(("en", "{0} selected"), ("fa", "{0} انتخاب شد"));
    /// <summary>SCRUM-1249: muted prompt shown in a persistent bottom bulk bar when no rows are selected.</summary>
    public TranslatableText SelectRows { get; init; } = TranslatableText.Of(
        ("en", "Select rows to act on them"), ("fa", "برای انجام عملیات، ردیف‌ها را انتخاب کنید"));
    public TranslatableText SelectAllMatching { get; init; } = TranslatableText.Of(("en", "Select all {0}"), ("fa", "انتخاب همه {0}"));
    public TranslatableText ClearSelection { get; init; } = TranslatableText.Of(("en", "Clear"), ("fa", "پاک کردن"));
    public TranslatableText Filter { get; init; } = TranslatableText.Of(("en", "Filter"), ("fa", "فیلتر"));
    public TranslatableText Delete { get; init; } = TranslatableText.Of(("en", "Delete"), ("fa", "حذف"));
    /// <summary>The label of the row action menu; optional so existing definition texts remain valid.</summary>
    public TranslatableText More { get; init; } = TranslatableText.Of(("en", "More actions"), ("fa", "عملیات بیشتر"));
    /// <summary>SCRUM-889: the tooltip of the toolbar button that shows or hides a docked summary strip (the counts under a list).</summary>
    public TranslatableText Summary { get; init; } = TranslatableText.Of(("en", "Summary counts"), ("fa", "خلاصه آمار"));
    public TranslatableText Previous { get; init; } = TranslatableText.Of(("en", "Previous page"), ("fa", "صفحه قبل"));
    public TranslatableText Next { get; init; } = TranslatableText.Of(("en", "Next page"), ("fa", "صفحه بعد"));
    public TranslatableText Page { get; init; } = TranslatableText.Of(("en", "Page {0} of {1}"), ("fa", "صفحه {0} از {1}"));
    public TranslatableText PageSize { get; init; } = TranslatableText.Of(("en", "Rows per page"), ("fa", "تعداد ردیف در صفحه"));

    /// <summary>The scope choice "only me" of a saved view (SCRUM-793); optional, a page that writes no texts block or an older one keeps this
    /// default.</summary>
    public TranslatableText ViewScopeMe { get; init; } = TranslatableText.Of(("en", "Only me"), ("fa", "فقط من"));
    /// <summary>SCRUM-937: the first count pill of <see cref="DataGridOptions.Facets"/>, the one that clears the facet filter.</summary>
    public TranslatableText All { get; init; } = TranslatableText.Of(("en", "All"), ("fa", "همه"));
    /// <summary>SCRUM-929: the last command of the Columns panel; it forgets the widths, hidden and pinned columns and density this user chose and
    /// shows the definition's layout again (the baseline "Reset columns").</summary>
    public TranslatableText ResetColumns { get; init; } = TranslatableText.Of(("en", "Reset columns"), ("fa", "بازنشانی ستون‌ها"));
    /// <summary>SCRUM-937 (re-audit): the baseline pager had First and Last next to Previous and Next.</summary>
    public TranslatableText First { get; init; } = TranslatableText.Of(("en", "First page"), ("fa", "صفحه اول"));
    public TranslatableText Last { get; init; } = TranslatableText.Of(("en", "Last page"), ("fa", "صفحه آخر"));
    /// <summary>The status of a list of more than one page: {0} first row, {1} last row, {2} all rows (the baseline "Showing 1-20 of 57 records").</summary>
    public TranslatableText Showing { get; init; } = TranslatableText.Of(("en", "Showing {0}-{1} of {2} records"), ("fa", "نمایش {0} تا {1} از {2} رکورد"));

    /// <summary>A column of type <c>due-date</c>, {0} is the number of days: one day late, more days late, today, one day left, more days left.</summary>
    public TranslatableText DayOverdue { get; init; } = TranslatableText.Of(("en", "{0} day overdue"), ("fa", "{0} روز معوق"));
    public TranslatableText DaysOverdue { get; init; } = TranslatableText.Of(("en", "{0} days overdue"), ("fa", "{0} روز معوق"));
    public TranslatableText DueToday { get; init; } = TranslatableText.Of(("en", "Due today"), ("fa", "امروز"));
    public TranslatableText DayLeft { get; init; } = TranslatableText.Of(("en", "{0} day left"), ("fa", "{0} روز مانده"));
    public TranslatableText DaysLeft { get; init; } = TranslatableText.Of(("en", "{0} days left"), ("fa", "{0} روز مانده"));

    /// <summary>The grid texts a page gets when it writes none (SCRUM-743: a stored page needs no texts block); every text has both languages, the
    /// page may still replace any of them.
    /// Every text is optional (R4/R2 of the Typed Baseline): a page may write only the texts it changes.</summary>
    public static GridTexts Default { get; } = new();
}

/// <summary>Inputs of <see cref="PemsDataGrid"/>. The endpoint answers <c>GET url?page=&amp;pageSize=&amp;sort=&amp;q=&amp;f.column=op:value</c> with
/// <c>{ items: [...], total: n }</c> (see <c>GridQueryExtensions</c>).</summary>
public sealed record DataGridOptions : FrameOptions
{
    public required string Id { get; init; }
    public required string Url { get; init; }
    public string IdField { get; init; } = "id";
    public required IReadOnlyList<GridColumn> Columns { get; init; }
    /// <summary>Null uses <see cref="GridTexts.Default"/>.</summary>
    public GridTexts? Texts { get; init; }
    public int PageSize { get; init; } = 100;
    /// <summary>Row height in pixels; fixed, so only the rows in view are written.</summary>
    public int RowHeight { get; init; } = 36;
    /// <summary>Height of the scroll area in pixels.</summary>
    public int Height { get; init; } = 480;
    public string Density { get; init; } = "compact";
    /// <summary>The general look of the list: <c>minimal</c> (icon tools, the filter row behind a button, the page's filters, counts and create button in
    /// the list), <c>embedded</c> (the same tools in a small list beside other parts), <c>collapsible</c> (a one-row strip that starts folded behind the
    /// counts button), <c>toolbar</c> (a one-row bar of actions as wide as its place), <c>facets</c> (a one-row strip whose counts look clickable);
    /// <c>default</c> is the plain list with text buttons.</summary>
    public string? Variant { get; init; } = "embedded";
    /// <summary>Typed Baseline shared size (<c>sm</c>, <c>md</c> or <c>lg</c>; null keeps default <c>md</c>).</summary>
    public string? Size { get; init; }
    public bool Selectable { get; init; }
    public IReadOnlyList<GridBulkAction> BulkActions { get; init; } = [];
    public string? ExportUrl { get; init; }
    /// <summary>Saved views are kept per user in the browser under this key; null turns saved views off.</summary>
    public string? ViewsKey { get; init; }
    public string? Css { get; init; }
    /// <summary>SCRUM-845: a row property; a row whose value is true is drawn with emphasis (bold), e.g. an unread letter. Null draws every row the
    /// same.</summary>
    public string? EmphasisField { get; init; }
    /// <summary>SCRUM-845: keyboard shortcuts of the grid (see <see cref="GridKey"/>); none by default.</summary>
    public IReadOnlyList<GridKey> Keys { get; init; } = [];
    /// <summary>SCRUM-937 (Typed Baseline, audit row G-04): <c>viewport</c> fits the grid to the window (height to the bottom of the window, columns scaled
    /// to the width), as every list page does; <c>content</c> keeps the declared <see cref="Height"/> and column widths, as every other look does.</summary>
    public string? Fit { get => _fit ?? (Variant == Minimal ? "viewport" : null); init => _fit = value; }
    private readonly string? _fit;
    /// <summary>SCRUM-937 (G-07): clickable count pills in the footer that filter one column; null shows none.</summary>
    public GridFacets? Facets { get; init; }
    /// <summary>The links of the page that stand in the toolbar of this list; null leaves them where the page has them.</summary>
    public GridDockLinks? DockLinks { get; init; }
    /// <summary>SCRUM-845 (R2 F-e, the baseline cartable settings): the personal settings of this list (reading pane, mark read on open, confirm
    /// before a delete, page size, density,
    /// shortcuts, chosen and frozen columns) behind a Settings button; null shows no button and the grid behaves as before.</summary>
    public GridSettings? Settings { get; init; }
    /// <summary>SCRUM-1249: optional row field holding a semantic row tone (<c>danger</c>, <c>warning</c>, <c>muted</c>, <c>strikethrough</c>).</summary>
    public string? RowToneField { get; init; }
    /// <summary>SCRUM-1249: <c>bottom</c> pins a minimal persistent bulk action bar at the bottom of the grid (matching reference cartable);
    /// null/<c>top</c> keeps baseline.</summary>
    public string? BulkPosition { get; init; }
    /// <summary>SCRUM-1249: whether the top toolbar (search, filter, columns, density) is shown; defaults to <c>true</c>.</summary>
    public bool ShowToolbar { get; init; } = true;

    /// <summary>What the page gives this list; the page engine fills it, a definition never does.</summary>
    internal GridPlaces? Places { get; init; }
    /// <summary>A strip of one row: no search, tools or pager. With actions it is a bar of buttons, not a strip of counts.</summary>
    internal bool OneRow => PageSize == 1;
    internal bool IsActionBar => OneRow && Columns.Any(c => c.Type == "actions");
    /// <summary>The looks whose tools are icons, with the search box and the filter row behind their buttons.</summary>
    internal bool IconTools => Variant is Minimal or "embedded";
    /// <summary>The look of a list page: the filter bar, the counts and the create button of the page stand in the list.</summary>
    internal bool TakesPageParts => Variant == Minimal;
    /// <summary>A strip that starts folded behind the counts button of the list it stands in.</summary>
    internal bool Folded => Variant == "collapsible";
    private const string Minimal = "minimal";
}

/// <summary>
/// SCRUM-845 (R2 F-e, the baseline letters "settings": OpenPreviewPane, MarkReadOnOpen, ConfirmTrash, PageSize, Density, FrozenColumns,
/// HiddenColumns): what each user may choose for a list.
/// The definition gives the defaults and names what the choices act on; the user's choices are kept per user, in the browser and, when the grid has a
/// <see cref="DataGridOptions.ViewsKey"/>, also in the saved views store of the server (list <c>{viewsKey}.settings</c>, view <c>settings</c>, scope
/// user), so they follow the user to another device.
/// </summary>
public sealed record GridSettings
{
    /// <summary>The page the reading pane shows for a row, <c>{id}</c> and <c>{raw.field}</c> replaced as in a row action (a path of this site);
    /// empty: the row's own view, details or open link.</summary>
    public string? PreviewUrl { get; init; }
    /// <summary>SCRUM-1249: optional row field displayed as the reading pane header title.</summary>
    public string? TitleField { get; init; }
    /// <summary>SCRUM-1249: optional row-action keys (e.g. reply, refer) surfaced directly in the reading pane header.</summary>
    public IReadOnlyList<string>? PaneActions { get; init; }
    /// <summary>The reading pane a user starts with: <c>off</c> (a row opens its page, as before) or <c>side</c> (a row opens beside the list).</summary>
    public string Pane { get; init; } = "off";
    /// <summary>The key of a <c>post</c> row action run quietly when a row is opened (in its page or in the pane), e.g. <c>read</c>; the row loses
    /// its emphasis. Empty: no such choice.</summary>
    public string? MarkReadAction { get; init; }
    /// <summary>The default of the "mark as read when opened" choice.</summary>
    public bool MarkRead { get; init; } = true;
    /// <summary>The key of the row and bulk action (e.g. <c>trash</c>) whose confirmation a user may turn off; its own confirm text is asked while
    /// the choice is on. Empty: no such choice.</summary>
    public string? ConfirmAction { get; init; }
    /// <summary>The default of the "ask before" choice.</summary>
    public bool Confirm { get; init; } = true;
    /// <summary>The page sizes a user may choose (the pager and the panel offer the same).</summary>
    public IReadOnlyList<int> PageSizes { get; init; } = [20, 50, 100];
    /// <summary>Null uses the default texts; a definition may write only the texts it changes.</summary>
    public GridSettingsTexts? Texts { get; init; }
}

/// <summary>SCRUM-845: the texts of the settings panel and the reading pane (the density, page size and columns texts are those of <see
/// cref="GridTexts"/>).</summary>
public sealed record GridSettingsTexts
{
    public TranslatableText Settings { get; init; } = TranslatableText.Of(("en", "Settings"), ("fa", "تنظیمات"));
    public TranslatableText ReadingPane { get; init; } = TranslatableText.Of(("en", "Reading pane"), ("fa", "پنل خواندن"));
    public TranslatableText PaneOff { get; init; } = TranslatableText.Of(("en", "Off"), ("fa", "خاموش"));
    public TranslatableText PaneSide { get; init; } = TranslatableText.Of(("en", "Beside the list"), ("fa", "کنار فهرست"));
    public TranslatableText MarkRead { get; init; } = TranslatableText.Of(("en", "Mark as read when opened"), ("fa", "هنگام باز کردن، خوانده‌شده علامت بخورد"));
    public TranslatableText Confirm { get; init; } = TranslatableText.Of(("en", "Ask before deleting"), ("fa", "پیش از حذف بپرس"));
    public TranslatableText Shortcuts { get; init; } = TranslatableText.Of(("en", "Keyboard shortcuts"), ("fa", "میان‌برهای صفحه‌کلید"));
    public TranslatableText OpenPage { get; init; } = TranslatableText.Of(("en", "Open in its page"), ("fa", "باز کردن در صفحه خودش"));
    public TranslatableText Close { get; init; } = TranslatableText.Of(("en", "Close the reading pane"), ("fa", "بستن پنل خواندن"));
}

/// <summary>SCRUM-937: count pills over one column. <see cref="Source"/> is a local data source (<c>/d/{key}</c>) whose rows carry <see
/// cref="Field"/> and <c>count</c>;
/// a pill writes its value as the filter of that column (the same plain text a typed filter writes), the first pill (<see cref="GridTexts.All"/>)
/// clears it.</summary>
public sealed record GridFacets
{
    public required string Field { get; init; }
    public required string Source { get; init; }
}

/// <summary>The links of the content blocks <see cref="From"/> (their ids, separated by commas) stand in the toolbar of the list. <see cref="Icons"/> gives
/// one Bootstrap icon per link in link order: a link with an icon shows only the icon, its text is the label; one without keeps its text.</summary>
public sealed record GridDockLinks
{
    public required string From { get; init; }
    public IReadOnlyList<string> Icons { get; init; } = [];
}

/// <summary>What a page writes into the frame of a list (<see cref="PEMS.UI.Rendering.PageParts"/>): finished markup, and the links to draw as tools.</summary>
internal sealed record GridPlaces
{
    /// <summary>The navigation strip, at the start of the toolbar.</summary>
    public string? Strip { get; init; }
    /// <summary>The view switch, before the tools.</summary>
    public string? Switch { get; init; }
    /// <summary>The filter bar of the page, behind its button, and how many of its filters are in use.</summary>
    public string? Filters { get; init; }
    public int UsedFilters { get; init; }
    /// <summary>The one-row strip of counts under the footer; folded, it waits behind its button.</summary>
    public string? Counts { get; init; }
    public bool CountsFolded { get; init; }
    public string? Create { get; init; }
    public IReadOnlyList<GridLink> Links { get; init; } = [];
    /// <summary>The buttons of the page that run an action.</summary>
    public string? Buttons { get; init; }
}

internal sealed record GridLink(string Href, TranslatableText Text, string? Css, string? Icon);
