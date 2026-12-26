namespace PEMS.UI.Abstractions;

/// <summary>The input kinds a form field can take. A kind maps to exactly one component.</summary>
public enum FieldKind
{
    Text,
    TextArea,
    Number,
    Date,
    Select,
    Checkbox,
    File,
    /// <summary>
    /// Formatted text (HTML) edited with the shared rich-text editor (SCRUM-59). The posted HTML is untrusted: the server must run it through
    /// <c>FormValueSanitizer</c> / <c>IRichTextSanitizerService</c> before it is stored or shown.
    /// </summary>
    RichText,
    /// <summary>Secret text: never rendered back into the page, the browser is told not to autofill an old password.</summary>
    Password,
    /// <summary>Decimal amount typed with the decimal keypad; the value is data, formatting for display is the locale's job.</summary>
    Money,
    Time,
    /// <summary>One choice out of <see cref="FieldDescriptor.Options"/>, shown as a radio group.</summary>
    Radio,
    /// <summary>A boolean shown as a switch (a checkbox with the switch role).</summary>
    Switch,
    /// <summary>Free tags typed as one comma separated text; works without script and posts one value.</summary>
    Tags,
    /// <summary>A grid of checkboxes: <see cref="FieldDescriptor.Options"/> are the rows and <see cref="FieldDescriptor.Columns"/> the columns; it posts one list of "row|column" values.</summary>
    CheckboxMatrix,
    DateTime,
    /// <summary>Several choices out of <see cref="FieldDescriptor.Options"/> (or <see cref="FieldDescriptor.OptionsFrom"/>), shown as a group of checkboxes; it posts the chosen values, kept as one comma separated text (SCRUM-821).</summary>
    MultiSelect
}

/// <summary>
/// Who owns a field (SCRUM-515): <see cref="Platform"/> fields are delivered and changed only by product updates and are read-only for the customer; <see cref="Application"/> fields (the default) belong to the customer
/// and are never touched by an update.
/// </summary>
public enum FieldOwner { Application, Platform }

/// <summary>One choice of a <see cref="FieldKind.Select"/> field. <see cref="Value"/> is data and is never translated.</summary>
public sealed record FieldOption
{
    public required string Value { get; init; }
    public required TranslatableText Label { get; init; }
}

/// <summary>
/// Describes one form field as data. Code-defined pages and the metadata engine build the same type, so there is one rendering path.
/// Every user-visible text is a <see cref="TranslatableText"/> input; the component holds none (ADR-0008).
/// </summary>
public sealed record FieldDescriptor
{
    public required string Name { get; init; }
    public required TranslatableText Label { get; init; }
    public FieldKind Kind { get; init; } = FieldKind.Text;
    public bool Required { get; init; }
    public bool ReadOnly { get; init; }
    /// <summary>Platform (ours, read-only in the designer, changed by product updates) or application (the customer's, the default). See <c>FormOwnership</c>.</summary>
    public FieldOwner Owner { get; init; } = FieldOwner.Application;
    public TranslatableText? HelpText { get; init; }
    public int? MaxLength { get; init; }
    public IReadOnlyList<FieldOption>? Options { get; init; }
    /// <summary>The columns of a <see cref="FieldKind.CheckboxMatrix"/>.</summary>
    public IReadOnlyList<FieldOption>? Columns { get; init; }
    public TranslatableText? Placeholder { get; init; }

    // SCRUM-578 (form engine): what a stored form says about a field besides its look. Every condition is an expression (ADR-0015) that reads only the roots values, user and request.
    /// <summary>The field is shown (and its value is used) only while this condition is true; no condition = always.</summary>
    public string? Visible { get; init; }
    /// <summary>The field is required while this condition is true (in addition to <see cref="Required"/>).</summary>
    public string? RequiredWhen { get; init; }
    /// <summary>The field is read only while this condition is true (in addition to <see cref="ReadOnly"/>); a read-only value posted by the browser is ignored.</summary>
    public string? ReadOnlyWhen { get; init; }
    public int? MinLength { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    /// <summary>A regular expression the whole value must match (checked with a time limit).</summary>
    public string? Pattern { get; init; }
    /// <summary>Extra rules: each expression must be true, else the message is the error of the field.</summary>
    public IReadOnlyList<FieldRule>? Rules { get; init; }
    /// <summary>Replaces the built-in message of a check (required, maxLength, ...), in both languages.</summary>
    public FieldMessages? Messages { get; init; }
    /// <summary>The key of a data-source definition that gives the options of a Select or Radio field (resolved for the request by the pipeline).</summary>
    public string? OptionsFrom { get; init; }
    /// <summary>The same source of options written in the field itself (SCRUM-1250, wave 3 model basis): the payload of a data source (<c>kind</c> static or provider, <c>parameters</c>), read with the rights of the user as <see cref="OptionsFrom"/> is. Instead of <see cref="Options"/> and <see cref="OptionsFrom"/>; a model's own form needs no separate data-source definition for it.</summary>
    public System.Text.Json.Nodes.JsonObject? OptionsSource { get; init; }

    /// <summary>SCRUM-1384: a Select or MultiSelect whose choices come from <see cref="OptionsFrom"/> (or <see cref="OptionsSource"/>) a page at a time while the user types or scrolls, so a list of any length is not sent with the form.</summary>
    public bool Searched { get; init; }
    /// <summary>The address that answers a <see cref="Searched"/> field; the host sets it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SearchUrl { get; init; }

    /// <summary>SCRUM-835: a Select whose choices are searched on the server while the user types (the shared paged search select): the type of the global search that answers it (<c>Equipment</c>, <c>Employee</c>, ...; /SearchApi?type=...). Instead of <see cref="Options"/> and <see cref="OptionsFrom"/>; a value already known (a prefilled form) is shown as the one choice until the user searches.</summary>
    public string? SearchSource { get; init; }

    /// <summary>SCRUM-835: the value a new form starts with when nothing else fills the field (a link value or a loaded record wins): the text of the value (<c>Normal</c>, <c>true</c> for a checkbox, <c>5</c>).</summary>
    public string? Default { get; init; }
    /// <summary>SCRUM-835: the step of a number field (<c>0.5</c>, <c>0.01</c>, <c>any</c>); without it the browser accepts whole numbers only.</summary>
    public string? Step { get; init; }
    /// <summary>SCRUM-830: the field is posted but not shown (a record id or a part code the form is opened for, filled from the link or the loaded record); the user sees no label and no input.</summary>
    public bool Hidden { get; init; }
    /// <summary>SCRUM-826: a Select whose choices follow another field: the name of that field. The server still checks the posted value against <c>optionsFrom</c> (the full list); the page script reloads the choices from <see cref="DependsSource"/> when the other field changes.</summary>
    public string? DependsOn { get; init; }
    /// <summary>SCRUM-826: the key of a grid data source whose rows (<c>value</c>, <c>label</c>) are the choices for the value of the field named in <see cref="DependsOn"/>; the value is passed as <c>f.{DependsArg}</c>.</summary>
    public string? DependsSource { get; init; }
    /// <summary>SCRUM-826: the argument name of the data source that takes the value of the other field.</summary>
    public string? DependsArg { get; init; }
    /// <summary>SCRUM-840: a richText field only: the address of the action that stores a picture chosen in the editor (<c>POST /a/{key}</c>, the file in <c>file</c>, answered as JSON with the address of the picture in <c>result</c>); without it the editor has no picture button.</summary>
    public string? UploadUrl { get; init; }
    /// <summary>SCRUM-845: a <see cref="FieldKind.MultiSelect"/> whose order counts (an approval chain): shown as the searchable list instead of checkboxes; the chosen values are posted in the order they were chosen.</summary>
    public bool Ordered { get; init; }
    /// <summary>
    /// SCRUM-939 (F-01, Typed Baseline): a Select shown as the searchable dropdown whatever its number of choices. Without it a select becomes searchable only from
    /// 8 choices, as at the baseline (a short list stays the plain browser select).
    /// </summary>
    public bool Searchable { get; init; }
    /// <summary>SCRUM-932: a <see cref="FieldKind.CheckboxMatrix"/> with a toggle at the start of each row that ticks or clears the whole row (the baseline permission matrix had it). Off by default.</summary>
    public bool RowToggles { get; init; }
    /// <summary>SCRUM-932: a <see cref="FieldKind.CheckboxMatrix"/> with a toggle in each column header that ticks or clears the column for the rows shown. Off by default.</summary>
    public bool ColumnToggles { get; init; }
    /// <summary>SCRUM-932: a <see cref="FieldKind.CheckboxMatrix"/> with a text box above it that shows only the rows whose label contains the text. Off by default.</summary>
    public bool RowFilter { get; init; }
    /// <summary>
    /// SCRUM-845 (R2 F-g, the baseline compose "template" picker): choosing a value opens the form again with the value in its address (<c>?{name}={value}</c>), so
    /// the form's load and the pre-fill read it (a template fills the letter). The field is a choice of the screen, not a value of the record: it is not handed to the action.
    /// A select field only; off by default.
    /// </summary>
    public bool Reload { get; init; }
    /// <summary>SCRUM-830: a File field that takes several files (the action reads them as a list).</summary>
    public bool Multiple { get; init; }
    /// <summary>SCRUM-830: a File field offers only these extensions in the file dialog (<c>.pdf,.xlsx</c>); the upload profile of the action still decides what is accepted.</summary>
    public string? Accept { get; init; }
    /// <summary>
    /// SCRUM-820: the request values an <see cref="OptionsFrom"/> source reads: the key is the argument name the data source declares (<c>param:classId</c>), the value is the name of the query value of the form address
    /// (<c>/f/key?classId=5</c>; the record id of <c>/f/key/{id}</c> is <c>id</c>). Only these names reach the source and they only filter its choices; without a value the field has no choices.
    /// </summary>
    public IReadOnlyDictionary<string, string>? OptionsArgs { get; init; }
    /// <summary>Columns this field takes in the form grid (1 to the form's <c>columns</c>).</summary>
    public int? Span { get; init; }
    /// <summary>Shows the value grouped as the user types (SCRUM-386): <c>9</c> a digit, <c>A</c> a letter, <c>*</c> a letter or digit, any other character a separator ("9999-9999-9999-9999", "AA99 9999"). The value that is posted and stored has no separators (<see cref="PEMS.UI.Abstractions.FieldMask"/>).</summary>
    public string? Mask { get; init; }
    /// <summary>The on-screen keyboard hint (SCRUM-374): numeric, decimal, tel, email, url or text; money fields and all-digit masks get one by themselves.</summary>
    public string? InputMode { get; init; }
    /// <summary>
    /// RichText only (SCRUM-776): the merge fields the editor lists in its "insert field" picker. <see cref="FieldOption.Value"/> is the token name (a letter, then letters, digits, dots or underscores), the label is what the picker shows;
    /// choosing one inserts <c>{{value}}</c> at the cursor. The tokens are plain text: a record-view template (<c>RecordViewField.Template</c>) replaces them by the values of the record.
    /// </summary>
    public IReadOnlyList<FieldOption>? MergeFields { get; init; }
    /// <summary>
    /// SCRUM-996 (baseline MR item rows): a <see cref="FieldKind.TextArea"/> whose lines are rows of columns (<c>description | part | qty | unit</c>) is edited as a table
    /// of rows with Add and Remove (pems-item-rows.js). The post is unchanged: one line per row, the column values joined by <c>" | "</c> in the order of the columns,
    /// so the action reads it as before and the textarea stays the fallback without script. Null keeps the textarea.
    /// </summary>
    public FieldItemRows? ItemRows { get; init; }
    /// <summary>
    /// SCRUM-947 (R4, the baseline technical-class suggestion): a text field that, once the user stops typing, asks a data source for its text and fills other fields
    /// with the one item found, or shows the items found as candidates to pick when there are several. Null: no suggestion.
    /// </summary>
    public FieldSuggest? Suggest { get; init; }
    /// <summary>
    /// SCRUM-947 (R4, the baseline duplicate / part-number / manufacturer checks and the part-number format preview): a read-only result under the field, read from a data source
    /// with the field's value and other values of the form, refreshed when they change. It never writes a value. Null: no check.
    /// </summary>
    public FieldCheck? Check { get; init; }
    /// <summary>SCRUM-1218: the browser's autofill hint (<c>username</c>, <c>current-password</c>, <c>new-password</c>, <c>one-time-code</c>, <c>email</c>, <c>off</c>); null keeps the default (a password field: <c>new-password</c>).</summary>
    public string? AutoComplete { get; init; }
    /// <summary>SCRUM-1218: the field takes the focus when the page opens (one per page).</summary>
    public bool AutoFocus { get; init; }
    /// <summary>SCRUM-1218: the writing direction of the value (<c>ltr</c> for codes, tokens and e-mail addresses on a Persian page); null follows the page.</summary>
    public string? Dir { get; init; }
    /// <summary>SCRUM-1218: false turns the browser spelling check off (codes, tokens); null keeps the browser default.</summary>
    public bool? SpellCheck { get; init; }
    /// <summary>SCRUM-1218: the visible lines of a text area.</summary>
    public int? Rows { get; init; }
    /// <summary>SCRUM-1013: a Bootstrap icon shown inside the input at its end (<c>bi-person</c>, <c>bi-lock</c>); null shows none and the output is unchanged.</summary>
    public string? Icon { get; init; }
    /// <summary>SCRUM-1013: a password field gets a show/hide button inside the input (pems-form.js switches the input type).</summary>
    public bool Reveal { get; init; }
    /// <summary>SCRUM-1013: the label is read by screen readers only (a compact form that shows the placeholder instead).</summary>
    public bool LabelHidden { get; init; }
    /// <summary>SCRUM-1370: the value is typed anew each time (a one-time code, a token): it is never written back into the page, as a <see cref="FieldKind.Password"/> value never is.</summary>
    public bool Secret { get; init; }
    /// <summary>What of <paramref name="value"/> may go back into the page: never a password, never a value the definition calls secret.</summary>
    public string? Written(string? value) => Kind == FieldKind.Password || Secret ? null : value;
    /// <summary>SCRUM-1370: a local link at the end of the line of a check box ("Remember me ... Forgot password?").</summary>
    public FieldLink? Link { get; init; }
    /// <summary>
    /// SCRUM-1222 (was the standalone pems-tree-select, SCRUM-513): a <see cref="FieldKind.Select"/> field that picks one node of a large tree (functional location,
    /// organization unit, PBS) one level at a time from <see cref="FieldTree.Source"/> (pems-tree-select.js). The value is posted as a hidden input with the field's name.
    /// Null keeps the select and the output is unchanged.
    /// </summary>
    public FieldTree? Tree { get; init; }
    /// <summary>
    /// SCRUM-1222 (was the standalone pems-uploader, SCRUM-580): a <see cref="FieldKind.File"/> field gets drag and drop, the list of the chosen files and the size and
    /// type check before the post (pems-upload.js); <see cref="Multiple"/> and <see cref="Accept"/> apply as before. Null keeps the plain file input and the output is unchanged.
    /// </summary>
    public FieldUpload? Upload { get; init; }
    /// <summary>
    /// SCRUM-1251 (redesign §3.4d, the slug field): the name of the field the slug is made from (the English name). A <see cref="FieldKind.Text"/> field with it is read-only
    /// and, while the item is a draft, follows that field as it is typed (pems-slug.js; the rule is <c>PemsSlug.make</c>: lowercase, every run of other characters one
    /// <c>-</c>, no dash at either end, a letter first, at most 60). Null: no slug and the output is unchanged.
    /// </summary>
    public string? SlugFrom { get; init; }
    /// <summary>SCRUM-1251: the slug is checked on the server while the name is typed (debounced); a taken slug is replaced by the free one the server suggests, with a note. Null: no check.</summary>
    public FieldSlugCheck? SlugCheck { get; init; }
    /// <summary>SCRUM-1251: the item is published, so the slug is fixed: it no longer follows the name and is not checked, and a fa+en hint under the field says so.</summary>
    public bool SlugFrozen { get; init; }
    /// <summary>
    /// SCRUM-1265: the slug is frozen while this condition (an expression over values, user and request, like <see cref="ReadOnlyWhen"/>) is true, in addition to <see cref="SlugFrozen"/>; for an
    /// edit form that serves draft and published items (<c>values.published == 'true'</c>), so an unpublished item's slug keeps following its English name. The form engine evaluates it.
    /// </summary>
    public string? SlugFrozenWhen { get; init; }
}

/// <summary>
/// SCRUM-1251: the uniqueness check of a slug field. <see cref="Url"/> is a local data source with its fixed filters (<c>/d/slug-available?f.kind=eq:field</c>,
/// SCRUM-1252); the page adds the filters <c>f.slug=eq:&lt;slug&gt;</c>, <c>f.self=eq:&lt;the slug the form opened with&gt;</c> (an edited item is not its own sibling) and
/// one <c>f.&lt;argument&gt;=eq:&lt;value&gt;</c> for each entry of <see cref="Scope"/> (argument name to the name of a field of the form: the module, model or parent
/// the slug is unique within). The first item of the answer says <c>{ available, suggestion, problem, message }</c>: when <c>available</c> is false the field takes
/// <c>suggestion</c> (the free slug with <c>-2</c>, <c>-3</c>, ...) and shows <see cref="Taken"/> (<c>{0}</c> the taken slug, <c>{1}</c> the free one; left out: the
/// built-in fa and en text), or the server's <c>message</c> for another problem (a reserved slug).
/// </summary>
public sealed record FieldSlugCheck
{
    public required string Url { get; init; }
    public IReadOnlyDictionary<string, string>? Scope { get; init; }
    public TranslatableText? Taken { get; init; }
}

/// <summary>
/// SCRUM-1222: the tree of a tree-picker field. <see cref="Source"/> is a local address that answers <c>?parentId=&amp;q=&amp;page=</c> with
/// <c>{ items: [{ value, text, sub?, hasChildren }], hasMore }</c> (no parentId: the roots; a search of two characters or more is a flat list over the whole tree).
/// The button shows the label of the chosen value from the field's options when it has them, else the value; the placeholder of the field shows when nothing is chosen.
/// A text left out is the built-in one, in fa and en.
/// </summary>
public sealed record FieldTree
{
    public required string Source { get; init; }
    public TranslatableText? Search { get; init; }
    public TranslatableText? Loading { get; init; }
    public TranslatableText? NoResults { get; init; }
    public TranslatableText? More { get; init; }
    public TranslatableText? Clear { get; init; }
}

/// <summary>
/// SCRUM-1222: the uploader of a File field. <see cref="MaxMb"/> is the largest single file in MB (left out: the host's upload setting). The texts left out are the
/// built-in ones in fa and en; in <see cref="TooBig"/> and <see cref="WrongType"/> <c>{0}</c> is the file name and <c>{1}</c> the limit or the allowed types.
/// </summary>
public sealed record FieldUpload
{
    public int? MaxMb { get; init; }
    public TranslatableText? Drop { get; init; }
    public TranslatableText? Choose { get; init; }
    public TranslatableText? TooBig { get; init; }
    public TranslatableText? WrongType { get; init; }
    public TranslatableText? Remove { get; init; }
}

/// <summary>
/// SCRUM-947: <see cref="Source"/> is a data source of this host (<c>/d/{key}</c> with its query; <c>{value}</c> is the typed text, <c>{name}</c> another field of the form). One item
/// fills the fields named in <see cref="Fill"/> (field name to a value of the item); several are listed by <see cref="LabelField"/> (else the first fill value) under
/// <see cref="Ambiguous"/> (<c>{0}</c> is the count) and the one the user picks fills them. A late answer for older text is dropped.
/// </summary>
public sealed record FieldSuggest
{
    public required string Source { get; init; }
    public required IReadOnlyDictionary<string, string> Fill { get; init; }
    public string? LabelField { get; init; }
    public TranslatableText? Ambiguous { get; init; }
    /// <summary>R4 (the baseline part request: the free text is the first line of the attributes text area): on a text area, only its first line is the typed text
    /// (<c>{value}</c>) and only a change of that line asks again. False: the whole value, on a text field.</summary>
    public bool FirstLine { get; init; }
}

/// <summary>
/// SCRUM-947: <see cref="Source"/> as in <see cref="FieldSuggest"/>. Each item is one line of the values named in <see cref="Columns"/> (e.g. code, match kind, description), in the tone
/// that <see cref="Tones"/> gives the item's <see cref="ToneField"/> value (success, danger, warning, info); <see cref="Found"/> (<c>{0}</c> the count) heads the lines and
/// <see cref="Empty"/> shows when nothing is found (nothing shown when null).
/// </summary>
public sealed record FieldCheck
{
    public required string Source { get; init; }
    public IReadOnlyList<string>? Columns { get; init; }
    public string? ToneField { get; init; }
    public IReadOnlyDictionary<string, string>? Tones { get; init; }
    public TranslatableText? Found { get; init; }
    public TranslatableText? Empty { get; init; }
}

/// <summary>SCRUM-996: the columns and texts of an item-rows field (<see cref="FieldDescriptor.ItemRows"/>). Null texts use the library's (Add item, Remove, "{0} (not catalogued)").</summary>
public sealed record FieldItemRows
{
    public required IReadOnlyList<FieldItemColumn> Columns { get; init; }
    public TranslatableText? Add { get; init; }
    public TranslatableText? Remove { get; init; }
    /// <summary>Shown under a lookup value that is not one of the source's items (the baseline "Use {0} (not catalogued)"); <c>{0}</c> is the value.</summary>
    public TranslatableText? NotCatalogued { get; init; }
}

/// <summary>
/// SCRUM-996: one column of an item-rows field. <see cref="Kind"/> <c>text</c>, <c>number</c> or <c>lookup</c>: a text box that suggests the items of the local data
/// source <see cref="Source"/> (<c>/d/{key}</c> with its query; <c>{q}</c> takes the typed text) by <see cref="ValueField"/> and <see cref="LabelField"/>. A typed value
/// that is not an item is kept and marked not catalogued; choosing an item fills the empty columns named in <see cref="Fill"/> (column key to a value of the item).
/// SCRUM-1419: <c>select</c> offers <see cref="Options"/>, or the items of <see cref="Source"/> read once, where <c>{name}</c> is the value of that field of the form.
/// </summary>
public sealed record FieldItemColumn
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string Kind { get; init; } = "text";
    public string? Source { get; init; }
    public string? ValueField { get; init; }
    public string? LabelField { get; init; }
    public IReadOnlyDictionary<string, string>? Fill { get; init; }
    public IReadOnlyList<FieldOption>? Options { get; init; }
}

/// <summary>A rule of a field or of the whole form: <see cref="Expression"/> must be true, otherwise <see cref="Message"/> is shown (on <see cref="Field"/> of a form rule, else on the form).</summary>
public sealed record FieldRule
{
    public required string Expression { get; init; }
    public required TranslatableText Message { get; init; }
    /// <summary>Form rules only: the field that shows the message.</summary>
    public string? Field { get; init; }
}

/// <summary>SCRUM-1370: a link beside a field: its text and a path of this site.</summary>
public sealed record FieldLink
{
    public required TranslatableText Label { get; init; }
    public required string Href { get; init; }
}

/// <summary>Messages a field overrides; a missing one keeps the engine's built-in text.</summary>
public sealed record FieldMessages
{
    public TranslatableText? Required { get; init; }
    public TranslatableText? MaxLength { get; init; }
    public TranslatableText? MinLength { get; init; }
    public TranslatableText? Pattern { get; init; }
    public TranslatableText? Min { get; init; }
    public TranslatableText? Max { get; init; }
    public TranslatableText? Invalid { get; init; }
    public TranslatableText? NotAllowed { get; init; }
}
