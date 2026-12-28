namespace PEMS.UI.Abstractions;

/// <summary>
/// Describes a whole form. <see cref="Action"/> is the post target; values and validation messages are state and travel separately
/// (see <see cref="FormState"/>), so the definition stays immutable and cacheable. Later one database row holds one definition.
/// </summary>
public sealed record FormDefinition
{
    public required string Id { get; init; }
    public required TranslatableText Title { get; init; }
    /// <summary>SCRUM-1225: the title of the browser page of a form with modes when it is not <see cref="Title"/> (a form without modes takes the page
    /// title from its definition).</summary>
    public TranslatableText? PageTitle { get; init; }
    /// <summary>The post target of a code-defined form; a stored form leaves it out (the form host posts to itself and runs <see cref="ActionKey"/>).</summary>
    public string Action { get; init; } = "";
    /// <summary>The key of the action definition the valid values are handed to (SCRUM-437).</summary>
    public string? ActionKey { get; init; }
    /// <summary>"Module.Action" the user needs to open the form (checked by the pipeline).</summary>
    public string? Permission { get; init; }
    /// <summary>Columns of the form grid (1 or 2); a field spans <see cref="FieldDescriptor.Span"/> of them.</summary>
    public int Columns { get; init; } = 1;
    /// <summary>Rules across fields (the end date after the start date); each names the field that shows the message.</summary>
    public IReadOnlyList<FieldRule>? Rules { get; init; }
    public required IReadOnlyList<FieldDescriptor> Fields { get; init; }
    /// <summary>SCRUM-1247: left out, the standard <see cref="DefaultTexts.Save"/>.</summary>
    public TranslatableText SubmitLabel { get; init; } = DefaultTexts.Save;
    /// <summary>SCRUM-1370: how the main submit button looks; null keeps the standard button.</summary>
    public FormSubmitLook? Submit { get; init; }
    /// <summary>SCRUM-1370: the page around the form already shows a heading, so the form draws no title of its own.</summary>
    public bool TitleHidden { get; init; }
    /// <summary>Ask the browser to confirm leaving the page after a value changed (pems-form.js).</summary>
    public bool WarnOnLeave { get; init; }
    /// <summary>An edit form that loads its saved values from a read operation (SCRUM-818): <c>/f/{key}/{id}</c> runs it and fills the fields of the same
    /// name from the first row.</summary>
    public FormLoad? Load { get; init; }
    /// <summary>More submit buttons besides the main one (SCRUM-840: save the draft, submit for approval): each runs its own action with the same values;
    /// the post names the chosen button in <c>__submit</c>.</summary>
    public IReadOnlyList<FormSubmitAction>? SubmitActions { get; init; }
    /// <summary>Optional reusable titled panels. Each field name may occur in one panel; unnamed fields render before the panels.</summary>
    public IReadOnlyList<FormSectionDefinition>? Sections { get; init; }
    /// <summary>Optional responsive regions for the sections. Without it, sections keep their original single-column stack.</summary>
    public FormLayoutDefinition? Layout { get; init; }
    /// <summary>Keeps the form actions visible at the viewport edge on long forms.</summary>
    public bool StickyActions { get; init; }
    /// <summary>An optional safe local link beside submit actions (for example, back to a list).</summary>
    public string? CancelUrl { get; init; }
    public TranslatableText? CancelLabel { get; init; }
    /// <summary>SCRUM-845: the question the main submit button asks first (send a letter); the other submit buttons do not ask.</summary>
    public TranslatableText? SubmitConfirm { get; init; }
    /// <summary>SCRUM-845: safe local links beside the actions (view the original, switch to another mode of the form), each shown only while its condition
    /// holds and every <c>{field}</c> of its address has a value.</summary>
    public IReadOnlyList<FormLink>? Links { get; init; }
    /// <summary>SCRUM-845: saves the form in the background while it has unsaved changes (a draft), through one of its <see cref="SubmitActions"/>; the
    /// answer's hidden values (the new id, the version) replace the page's.</summary>
    public FormAutoSave? AutoSave { get; init; }
    /// <summary>SCRUM-934, Typed Baseline (owner decision 2026-12-02; SCRUM-1024: variant): the general look this form chooses (<c>compact</c>,
    /// <c>card</c>, never a form key); the form root carries it as <c>data-pems-variant</c>. Null or <c>default</c> keeps the baseline form, byte for
    /// byte.</summary>
    public string? Variant { get; init; }
    /// <summary>SCRUM-934, Typed Baseline: the scale of this form (<c>sm</c>, <c>md</c>, <c>lg</c>), carried as <c>data-pems-size</c>. Null keeps the
    /// baseline form.</summary>
    public string? Size { get; init; }
    /// <summary>
    /// SCRUM-939, G-12 (owner decision 2026-12-03): where a link to this form (<c>/f/{key}</c>) opens. <c>page</c> or null (the default, as at the
    /// baseline): the form opens as its own page; <c>dialog</c>: a link to it opens the shared form dialog over the page that links to it. A single link
    /// can still ask for the dialog with its own modal flag.
    /// </summary>
    public string? OpenIn { get; init; }
    /// <summary>
    /// SCRUM-995 (TB-10, baseline register-incoming side panel): panes beside the fields, shown as tabs, each fed by the value of one field
    /// (<see cref="FormPanel"/>: a preview of the chosen files, or related rows read when a value is chosen). Null keeps the baseline form, byte for byte.
    /// </summary>
    public IReadOnlyList<FormPanel>? Panels { get; init; }
    /// <summary>SCRUM-995: the key of a <see cref="FormLayoutDefinition.Regions"/> entry the panels render in (the side column); null renders them after
    /// the fields.</summary>
    public string? PanelsRegion { get; init; }
    /// <summary>SCRUM-1268: more fields, worked out by a named source each time the form is opened or posted (<see cref="FormFieldsFrom"/>); they follow
    /// <see cref="Fields"/>.</summary>
    public FormFieldsFrom? FieldsFrom { get; init; }
}

/// <summary>
/// SCRUM-1268: where a form gets the fields its definition cannot know, for example the inputs of the part of a definition that is edited.
/// <see cref="Source"/> names the source. A field whose value is a name of something takes its options from <see cref="Names"/> (what it names to a data
/// source of options, read with the rights of the user), called with <see cref="NameArgs"/> (as <see cref="FieldDescriptor.OptionsArgs"/>).
/// </summary>
public sealed record FormFieldsFrom
{
    public required string Source { get; init; }
    public IReadOnlyDictionary<string, string>? Names { get; init; }
    public IReadOnlyDictionary<string, string>? NameArgs { get; init; }
}

/// <summary>
/// SCRUM-995: one pane of a form's side panel, bound to the field <see cref="Field"/>. <see cref="Kind"/> <c>files</c>: a preview of the files chosen in
/// that file field (pdf and images shown, other files listed by name), nothing is uploaded until the form is posted. <see cref="Kind"/> <c>rows</c>: when
/// the field's value changes, the local data address <see cref="Source"/> (a <c>/d/{key}</c> data source; <c>{value}</c> takes the value, encoded) is read
/// and its items are listed by <see cref="LabelField"/> and <see cref="SubField"/>, each a link to <see cref="Href"/> (local; <c>{name}</c> takes a value
/// of the item) when one is given. <see cref="Empty"/> is shown while there is nothing to show.
/// </summary>
public sealed record FormPanel
{
    public required string Key { get; init; }
    public required TranslatableText Title { get; init; }
    /// <summary><c>files</c> or <c>rows</c>.</summary>
    public string Kind { get; init; } = "rows";
    public required string Field { get; init; }
    public string? Source { get; init; }
    public string? LabelField { get; init; }
    public string? SubField { get; init; }
    public string? Href { get; init; }
    public TranslatableText? Empty { get; init; }
}

/// <summary>A background save of a form: every <see cref="Seconds"/> while a value changed, the form is posted with the submit action <see cref="Submit"/>
/// (files are not sent); <see cref="Flag"/> names a hidden field that is "true" in that post only.</summary>
public sealed record FormAutoSave
{
    public required string Submit { get; init; }
    public int Seconds { get; init; } = 30;
    public string? Flag { get; init; }
    /// <summary>Shown after a background save; <c>{0}</c> is the time.</summary>
    public required TranslatableText Saved { get; init; }
    /// <summary>Shown when a background save did not go through (the form keeps its changes).</summary>
    public required TranslatableText Failed { get; init; }
    /// <summary>SCRUM-893 (TB-05b, the baseline permission matrix saved each tick at once): the form is also saved shortly after each change, not only
    /// every <see cref="Seconds"/>. Off by default.</summary>
    public bool OnChange { get; init; }
}

/// <summary>A link of a form: <see cref="Href"/> is a local address whose <c>{field}</c> placeholders take the current values (encoded);
/// <see cref="Visible"/> is a condition over the values, like a field's.</summary>
public sealed record FormLink
{
    public required TranslatableText Label { get; init; }
    public required string Href { get; init; }
    public string? Visible { get; init; }
}

/// <summary>SCRUM-1370: the look of the main submit button of a form: its classes in place of the standard colour (<c>btn-danger</c>), an icon before the
/// label, and the text shown while the post is on its way.</summary>
public sealed record FormSubmitLook
{
    public string? Css { get; init; }
    public string? Icon { get; init; }
    public TranslatableText? Busy { get; init; }
}

public sealed record FormSectionDefinition
{
    public required string Key { get; init; }
    public required TranslatableText Title { get; init; }
    public TranslatableText? Description { get; init; }
    public required IReadOnlyList<string> Fields { get; init; }
    /// <summary>The key of a <see cref="FormLayoutDefinition.Regions"/> entry. Required only when the form declares a layout.</summary>
    public string? Region { get; init; }
    /// <summary>Overrides the form's field columns for this section (1 or 2).</summary>
    public int? Columns { get; init; }
    /// <summary>How the section surface is presented. Plain preserves the original output.</summary>
    public FormSectionPresentation Presentation { get; init; }
}

/// <summary>A responsive row of named form regions. Regions are full width below <see cref="Breakpoint"/> and use their 12-column spans from that
/// breakpoint.</summary>
public sealed record FormLayoutDefinition
{
    public string Breakpoint { get; init; } = "lg";
    public int Gap { get; init; } = 3;
    public required IReadOnlyList<FormRegionDefinition> Regions { get; init; }
}

public sealed record FormRegionDefinition
{
    public required string Key { get; init; }
    public int Span { get; init; } = 12;
}

/// <summary>How a form section is drawn: <c>plain</c> (the baseline), <c>card</c> (a surface), <c>tab</c> (SCRUM-1015: consecutive tab sections share one
/// tab strip), <c>summary</c> (SCRUM-1249: compact read-only one-line strip preserving hidden inputs), or <c>disclosure</c> (SCRUM-1249: collapsible native
/// details toggle).</summary>
public enum FormSectionPresentation { Plain, Card, Tab, Summary, Disclosure }

/// <summary>
/// The read operation that gives a form its saved values: a model and an action of the operation catalog, and the sources of its arguments (<c>param:id</c>
/// is the id of the address, any other <c>param:name</c> a value of the query string; <c>literal:</c> and <c>context:</c> as in a data source). Without
/// <see cref="Args"/> the operation gets the id as its <c>id</c> argument. The row is matched by name: a property whose name (first letter lower-case) is a
/// field of the form fills it.
/// </summary>
public sealed record FormLoad
{
    public string? Model { get; init; }
    public string? Action { get; init; }
    /// <summary>
    /// SCRUM-1250 (wave 2): a grid data source instead of an operation: the form's values are the first row of the source, read as <c>/d/{source}</c> reads
    /// it (with its permission and the row rights of the user); the args name the source's parameters (<c>param:id</c> the id of the address or of the
    /// query string, else a literal value).
    /// </summary>
    public string? Source { get; init; }
    public IReadOnlyDictionary<string, string>? Args { get; init; }
}

/// <summary>Per-request form state: current values (data) and validation error texts by field name.</summary>
public sealed record FormState
{
    public IReadOnlyDictionary<string, string?> Values { get; init; } = new Dictionary<string, string?>();
    public IReadOnlyDictionary<string, TranslatableText> Errors { get; init; } = new Dictionary<string, TranslatableText>();

    /// <summary>Names of the fields whose condition is false for the current values: they are rendered hidden (the browser shows them again when the values
    /// change).</summary>
    public IReadOnlyCollection<string> Hidden { get; init; } = [];
    /// <summary>Errors of the form as a whole (a rule across fields, a refused action).</summary>
    public IReadOnlyList<TranslatableText> FormErrors { get; init; } = [];

    public static FormState Empty { get; } = new();

    public string? ValueOf(string name) => Values.TryGetValue(name, out var v) ? v : null;
    public TranslatableText? ErrorOf(string name) => Errors.TryGetValue(name, out var e) ? e : null;
}

/// <summary>A further submit button of a form: its key (posted), its label and the key of the action it runs.</summary>
public sealed record FormSubmitAction
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public required string ActionKey { get; init; }
    /// <summary>SCRUM-995 (baseline "register and next"): after the action succeeded the same form opens empty for the next record instead of the action's
    /// own address.</summary>
    public bool Next { get; init; }
    /// <summary>SCRUM-995: with <see cref="Next"/>, the fields whose posted values fill the next form (the baseline "keep the sender" switch is a field
    /// named here).</summary>
    public IReadOnlyList<string>? Keep { get; init; }
}
