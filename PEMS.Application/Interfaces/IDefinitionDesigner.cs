using PEMS.Application.Common;
using PEMS.Application.Definitions;

namespace PEMS.Application.Interfaces;

/// <summary>The editor of the definitions as operations of the model <c>Designer</c>, so every page and form of the editor is a stored definition over them and
/// nothing of it is a compiled screen. An edit opens the draft when there is none and is one save of it (If-Match, checked again at validate and
/// publish).</summary>
public interface IDefinitionDesigner
{
    // ---- one place of any definition, by its pointer

    [PemsOperation("Designer", "SetValue", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetValueAsync(string reference, string pointer, string valueJson, string actor);

    /// <summary>Writes the inputs of one part of a definition into its open draft: <paramref name="valuesJson"/> is the posted fields of the part form (names
    /// to texts, see <see cref="DefinitionParts"/>).</summary>
    [PemsOperation("Designer", "SavePart", "Definitions.Edit")]
    Task<OperationAnswer> SavePartAsync(string reference, string pointer, string valuesJson, string actor);

    /// <summary>Removes the row a designer grid shows: <paramref name="rowId"/> is the <c>rowId</c> of the row (reference|pointer|index).</summary>
    [PemsOperation("Designer", "RemoveRow", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RemoveRowAsync(string rowId, string actor);

    /// <summary>Moves the row a designer grid shows one place <c>up</c> or <c>down</c>.</summary>
    [PemsOperation("Designer", "MoveRow", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveRowAsync(string rowId, string direction, string actor);

    // ---- the generic definition editor edits a value by its type, a fa/en text side by side, and reads the value it edits

    /// <summary>The value at <paramref name="pointer"/> of the draft (otherwise the published version) as one row for the editor's forms.</summary>
    [PemsOperation("Designer", "Value", "Definitions.View")]
    Task<List<DefinitionValueRow>> ValueAsync(string reference, string pointer);

    /// <summary>Sets a single value without writing JSON: <paramref name="type"/> <c>text</c>, <c>number</c> (invariant culture), <c>yes-no</c> (true/false,
    /// yes/no, 1/0) or <c>empty</c> (removes the property).</summary>
    [PemsOperation("Designer", "SetScalar", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetScalarAsync(string reference, string pointer, string? value, string type, string actor);

    /// <summary>Sets a fa/en text in one step, both languages required; other languages already in the text are kept.</summary>
    [PemsOperation("Designer", "SetText", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetTextAsync(string reference, string pointer, string textEn, string textFa, string actor);

    // ---- a step of the draft, and what publishing it changes

    /// <summary>Takes the last saved step of the open draft back.</summary>
    [PemsOperation("Designer", "UndoDraft", "Definitions.Edit")]
    Task<(bool Success, string? Error)> UndoDraftAsync(string reference, string actor);

    /// <summary>What publishing the draft changes, for a model with its workflows, a sentence a line; empty when there is nothing to publish.</summary>
    [PemsOperation("Designer", "PublishSummary", "Definitions.View")]
    Task<List<PublishSummary>> PublishSummaryAsync(string reference, string? culture = null);

    // ---- the lists of a model and a workflow whose items have a slug

    /// <summary>The values of one item of a slug list for the designers' forms (<c>slug</c> empty: a new item): the module and model slugs of the reference,
    /// and the slugs of its siblings in the draft (<c>taken</c>).</summary>
    [PemsOperation("Designer", "SlugItem", "Definitions.View")]
    Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null, string? culture = null);

    /// <summary>The items of a slug list as choices (value = slug, label = the title in the language of the request).</summary>
    [PemsOperation("Designer", "SlugOptions", "Definitions.View")]
    Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null, string? pointer = null);

    /// <summary>The definitions of a kind as choices: those the open definition holds, then the published ones; the key, with <paramref name="prefix"/> in
    /// front, and the name.</summary>
    [PemsOperation("Designer", "KeyOptions", "Definitions.View")]
    Task<List<SlugOption>> KeyOptionsAsync(string kind, string? prefix = null, string? culture = null, string? reference = null);

    /// <summary>What a page can show as choices: the components with a name (the texts <c>component.*</c>), then those that are definitions.</summary>
    [PemsOperation("Designer", "ComponentOptions", "Definitions.View")]
    Task<List<SlugOption>> ComponentOptionsAsync(string? culture = null, string? reference = null);

    /// <summary>The workflows of a model: their references and names, its own first; the one that is <paramref name="open"/> is marked, else the first.</summary>
    [PemsOperation("Designer", "Flows", "Definitions.View")]
    Task<List<FlowOption>> FlowsAsync(string reference, string? culture = null, string? open = null);

    /// <summary>Every model as a choice for a lookup (value = its address <c>m.x</c>).</summary>
    [PemsOperation("Designer", "ModelOptions", "Definitions.View")]
    Task<List<SlugOption>> ModelOptionsAsync(string? culture = null);

    /// <summary>Adds a field to a model draft (<c>Self</c> empty) or edits the field <c>Self</c>.</summary>
    [PemsOperation("Designer", "SaveModelField", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, ModelFieldInput input, string actor);

    // ---- the workflow designer: the status lifecycle of one model

    [PemsOperation("Designer", "CreateWorkflow", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateWorkflowAsync(string reference, string? slug, string titleEn, string titleFa, string actor);

    /// <summary>Adds a status to a workflow draft (<c>Self</c> empty) or edits the status <c>Self</c>; one status at most is the
    /// initial one (setting it clears the others).</summary>
    [PemsOperation("Designer", "SaveWorkflowStatus", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveWorkflowStatusAsync(string reference, WorkflowStatusInput input, string actor);

    /// <summary>Adds a transition to a workflow draft (<c>Self</c> empty) or edits the transition <c>Self</c>.</summary>
    [PemsOperation("Designer", "SaveWorkflowTransition", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveWorkflowTransitionAsync(string reference, WorkflowTransitionInput input, string actor);

    /// <summary>Adds an effect to a transition of a workflow draft.</summary>
    [PemsOperation("Designer", "AddWorkflowEffect", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddWorkflowEffectAsync(string reference, WorkflowEffectInput input, string actor);

    // ---- the module page: a module's models, workflows and screens, its menu order, enabled flag and licence key

    /// <summary>The modules (or the one module <paramref name="module"/>) with their settings (draft first) and how many models, workflows and screens they
    /// hold.</summary>
    [PemsOperation("Designer", "Modules", "Definitions.View")]
    Task<List<ModuleRow>> ModulesAsync(string? module = null, string? culture = null);

    /// <summary>The definitions of one kind (<c>model</c>, <c>workflow</c> or <c>screen</c>) whose key lies in the module <paramref name="module"/>.</summary>
    [PemsOperation("Designer", "ModuleParts", "Definitions.View")]
    Task<List<ModulePartRow>> ModulePartsAsync(string module, string kind, string? culture = null);

    /// <summary>What the editor shows beside the work: the way back to all modules, the module <paramref name="module"/> and its models, each under the model
    /// it is a line of; without a module, all modules.</summary>
    [PemsOperation("Designer", "Tree", "Definitions.View")]
    Task<List<TreeRow>> TreeAsync(string? module = null, string? culture = null);

    /// <summary>The name of a definition for its form.</summary>
    [PemsOperation("Designer", "Name", "Definitions.View")]
    Task<List<DefinitionName>> NameAsync(string reference);

    /// <summary>Saves the name of a definition; it is not part of the draft and counts at once.</summary>
    [PemsOperation("Designer", "SaveName", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveNameAsync(string reference, string titleEn, string titleFa, string actor);

    /// <summary>The values of the module forms: the module's settings (when <paramref name="module"/> is given), the slugs of every module and of the module's
    /// models.</summary>
    [PemsOperation("Designer", "ModuleValues", "Definitions.View")]
    Task<List<ModuleValues>> ModuleValuesAsync(string? module = null);

    /// <summary>Creates a module (its slug unique system-wide, made from the English name when empty), switched on, with its menu order and licence
    /// key.</summary>
    [PemsOperation("Designer", "CreateModule", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateModuleAsync(string? slug, string titleEn, string titleFa, string? order, string? license, string actor);

    /// <summary>Saves the name of a module and, in its draft, the enabled flag, the menu order and the licence key.</summary>
    [PemsOperation("Designer", "SaveModule", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModuleAsync(string module, string titleEn, string titleFa, string? enabled, string? order, string? license,
        string actor);

    /// <summary>Creates a model in the module (its slug unique within the module, made from the English name when empty), with no fields yet.</summary>
    [PemsOperation("Designer", "CreateModel", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateModelAsync(string module, string? slug, string titleEn, string titleFa, string actor);

    /// <summary>Every right of the models, flows and screens of a module with the roles the module gives it to; <paramref name="permission"/> narrows it to one
    /// (the form), <paramref name="model"/> to those of a model.</summary>
    [PemsOperation("Designer", "ModuleRights", "Definitions.View")]
    Task<List<RightRow>> ModuleRightsAsync(string module, string? permission = null, string? culture = null, string? model = null);

    /// <summary>The submenus a place may stand in, as choices: those of the open drafts of modules, then those of the menu.</summary>
    [PemsOperation("Designer", "MenuOptions", "Definitions.View")]
    Task<List<SlugOption>> MenuOptionsAsync(string? culture = null);

    /// <summary>The rights a part may ask, as choices: those of the module of <paramref name="reference"/>, then the ones to see a page.</summary>
    [PemsOperation("Designer", "RightOptions", "Definitions.View")]
    Task<List<SlugOption>> RightOptionsAsync(string reference, string? culture = null);

    /// <summary>Gives a right of the module to the roles of a comma separated list, in the draft of the module; an empty list takes it out of the
    /// module.</summary>
    [PemsOperation("Designer", "SaveRight", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveRightAsync(string module, string permission, string? roles, string actor);

    // ---- the graphical editor of a model and a workflow

    /// <summary>Puts an item of a list (<c>rowId</c>: <c>reference|pointer|index</c>) at the place <paramref name="to"/>, counted from 0.</summary>
    [PemsOperation("Designer", "MoveTo", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveToAsync(string rowId, int to, string actor);

    /// <summary>Takes an item of a slug list out of the draft. One that is published stays, because records may use it: it is no longer offered, and the same
    /// again brings it back.</summary>
    [PemsOperation("Designer", "RemoveItem", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RemoveItemAsync(string reference, string list, string slug, string actor);

    [PemsOperation("Designer", "SaveNextStatus", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveNextStatusAsync(string reference, NextStatusInput input, string actor);

    /// <summary>Shows a field of the model in its list or form (<paramref name="pointer"/>: the list of columns or fields), at the end (before the buttons of a
    /// row); what the rows read and what the form saves follow. <paramref name="step"/>: the step of the form that saves it, one of <see
    /// cref="SaveStepsAsync"/>, when more than one could.</summary>
    [PemsOperation("Designer", "AddLine", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddLineAsync(string reference, string pointer, string field, string? step, string actor);

    /// <summary>The steps of a form that could save one more field, in plain words, when it is not clear which one does; none when it is.</summary>
    [PemsOperation("Designer", "SaveSteps", "Definitions.View")]
    Task<List<SlugOption>> SaveStepsAsync(string reference, string pointer, string? culture = null);

    /// <summary>How a column or a form field (<paramref name="row"/>: <c>reference|pointer|index</c>) is shown: the values of its form; an empty name is the
    /// name of the field.</summary>
    [PemsOperation("Designer", "Line", "Definitions.View")]
    Task<List<LineValues>> LineAsync(string row);

    /// <summary>Saves the heading and the width (a column) or the label and whether it is wide (a form field); a line with nothing of its own is the name of
    /// the field again.</summary>
    [PemsOperation("Designer", "SaveLine", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveLineAsync(string row, string? titleEn, string? titleFa, int? width, string? wide, string actor, string? name = null);

    /// <summary>Takes a column or a form field (<c>rowId</c>) away; the field of the model and its data stay.</summary>
    [PemsOperation("Designer", "RemoveLine", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RemoveLineAsync(string rowId, string actor);

    /// <summary>What another type means for the data of a published field, counted in its table (<see cref="IFieldTypeChanges"/>); <paramref name="target"/> is
    /// the model a lookup points to.</summary>
    [PemsOperation("Designer", "TypeChange", "Definitions.View")]
    Task<List<TypeChangeRow>> TypeChangeAsync(string reference, string field, string to, string? target = null);

    [PemsOperation("Designer", "CheckTypeChange", "Definitions.Edit")]
    Task<(bool Success, string? Error)> CheckTypeChangeAsync(string reference, string field, string to, string? target = null);

    /// <summary>Gives a published field another type in the draft: <paramref name="values"/> is <c>convert</c> (what fits is converted, the old values are kept
    /// in an archive) or <c>empty</c>.</summary>
    [PemsOperation("Designer", "SaveTypeChange", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveTypeChangeAsync(string reference, string field, string to, string values, string actor, string? target = null);

    /// <summary>Takes one line of the product's version (<c>rowId</c>: <c>reference|pointer|name</c>, see <see cref="ProductLines"/>) into the draft of an
    /// installation's own copy.</summary>
    [PemsOperation("Designer", "TakeOver", "Definitions.Edit")]
    Task<(bool Success, string? Error)> TakeOverAsync(string rowId, string actor);

    /// <summary>What a reset to the product's version takes away: the own changes, with those of an open draft, in the words of the publish form.</summary>
    [PemsOperation("Designer", "ResetSummary", "Definitions.View")]
    Task<List<PublishSummary>> ResetSummaryAsync(string reference, string? culture = null);

    /// <summary>What nobody changes in the definition (<see cref="ReadOnlyParts"/>), each with its value and the reason;
    /// <paramref name="pointer"/>: only at or under that place.</summary>
    [PemsOperation("Designer", "ReadOnlyParts", "Definitions.View")]
    Task<List<ReadOnlyCard>> ReadOnlyPartsAsync(string reference, string? pointer = null, string? culture = null);

    /// <summary>The fields every record of a model has (<see cref="Slug.SystemColumns"/>).</summary>
    [PemsOperation("Designer", "BasicFields", "Definitions.View")]
    Task<List<ReadOnlyCard>> BasicFieldsAsync(string? culture = null);

    /// <summary>The model whose access this one takes (<c>access.of</c>); nothing when it says its own.</summary>
    [PemsOperation("Designer", "AccessSource", "Definitions.View")]
    Task<List<BorrowedFrom>> AccessSourceAsync(string reference, string? culture = null);
}

/// <summary>A value of a definition for the editor's forms; the field names of the forms are these names in camel case.</summary>
public sealed record DefinitionValueRow(string Ref, string Pointer, string Back, string Type, string Value, string Text, string TextEn, string TextFa,
    string Fixed = "", string Whole = "");

/// <summary>A module on the module page: its settings (draft first), its counts and whether it is published or has a draft.</summary>
public sealed record ModuleRow(string Module, string En, string Fa, bool Enabled, string Order, string License, int Models, int Workflows, int Screens,
    bool Published, bool Draft);

/// <summary>A model, workflow or screen of a module: its key, the model it belongs to (screens), its own slug and name.</summary>
public sealed record ModulePartRow(string Kind, string Key, string Model, string Slug, string En, string Fa, bool Published, bool Draft);

/// <summary>A right of a module: its permission, the name of the model or screen it is of, what it lets a role do, and the roles that have it (comma separated,
/// empty: nobody).</summary>
public sealed record RightRow(string Module, string Permission, string Part, string Right, string Roles);

/// <summary>The values of the module forms; <see cref="Taken"/> lists every module slug, <see cref="Models"/> the model slugs of the module (comma
/// separated).</summary>
public sealed record ModuleValues(string Module, string TitleEn, string TitleFa, string Enabled, string Order, string License, string Taken, string Models);

/// <summary>The values of one slug item for a form of the designer (the names of its fields are these names in camel case). <c>Published</c> is <c>true</c>
/// when the item is in the published version, so the form freezes its slug (<c>slugFrozenWhen</c>); an item that is not published keeps following its English
/// name.</summary>
public record SlugItemValues
{
    public string Ref { get; init; } = "";
    public string Module { get; init; } = "";
    public string Model { get; init; } = "";
    public string Item { get; init; } = "";
    public string Self { get; init; } = "";
    public string Slug { get; init; } = "";
    public string TitleEn { get; init; } = "";
    public string TitleFa { get; init; } = "";
    public string Taken { get; init; } = "";
    public string Published { get; init; } = "";
    /// <summary>"true" when something names the item, so its slug stays: a part of the model for a field, a role with its right for a step.</summary>
    public string Named { get; init; } = "";
}

/// <summary>A field of a model for its form. <c>FixedReason</c> says why its type cannot change here; <c>ChoicesOf</c> names the field its choices come
/// from.</summary>
public sealed record FieldItemValues : SlugItemValues
{
    public string Type { get; init; } = "";
    public string MaxLength { get; init; } = "";
    public string Precision { get; init; } = "";
    public string Scale { get; init; } = "";
    public string Required { get; init; } = "";
    public string DefaultValue { get; init; } = "";
    public string Target { get; init; } = "";
    public string Formula { get; init; } = "";
    public string ReadRoles { get; init; } = "";
    public string WriteRoles { get; init; } = "";
    public string HelpEn { get; init; } = "";
    public string HelpFa { get; init; } = "";
    public string Choices { get; init; } = "";
    public string Chosen { get; init; } = "";
    public string FixedType { get; init; } = "";
    public string FixedReason { get; init; } = "";
    /// <summary>The published choices that are no longer offered, as lines like <c>Choices</c>.</summary>
    public string RetiredChoices { get; init; } = "";
    public string ChoicesOf { get; init; } = "";
    public string ChoicesModule { get; init; } = "";
    public string ChoicesModel { get; init; } = "";
    public string ChoicesField { get; init; } = "";
}

public sealed record StatusItemValues(string Initial, string Final, string Tone) : SlugItemValues;

/// <summary>A step of a workflow for its form: its condition as rows, or as text when rows cannot say it, and its effects as sentences.</summary>
public sealed record TransitionItemValues(string From, string To, string Roles, string ConditionText, string ConditionMatch, string ConditionRows,
    string Effects) : SlugItemValues;

/// <summary>A row of the tree beside the work: a module (<c>Model</c> empty) or a model by its address; <c>Draft</c>: it has changes nobody published.</summary>
public sealed record TreeRow(string Key, string Module, string Model, string Label, string Icon, int Depth, bool Draft);

public sealed record DefinitionName(string Ref, string Key, string Module, string TitleEn, string TitleFa);

/// <summary>A choice of a designer select.</summary>
public sealed record SlugOption(string Value, string Label);

/// <summary>A workflow of a model as a choice; <paramref name="Open"/> for the one that is shown.</summary>
public sealed record FlowOption(string Value, string Label, bool Open);

/// <summary>A part that is only read, as a card of a card list: <c>Key</c> is its pointer or slug, <c>Title</c> its name and value, <c>Subtitle</c> the
/// reason.</summary>
public sealed record ReadOnlyCard(string Key, string Title, string Subtitle)
{
    public string Icon => "bi-lock";
    public bool Muted => true;
}

/// <summary>The model a part is taken from, and its module; <c>Title</c> is its name in the language of the reader.</summary>
public sealed record BorrowedFrom(string Key, string Module, string Title);

/// <summary>The values of the publish form: the definition (<c>Key</c>: the address of a model, empty for a module), how many changes there are, and the
/// changes as text.</summary>
public sealed record PublishSummary(string Ref, string Key, string Module, string Model, int Count, string Changes);

/// <summary>A column of a list or a field of a form: <c>Part</c> is list or form, <c>View</c> the list or form it is in.</summary>
public sealed record LineValues(string Row, string Module, string Model, string Part, string View, string Name, string TitleEn, string TitleFa, string Width,
    string Wide);

/// <summary>What a type change does: the types, the rows of the table, how many values fit the new type and how many do not, some that do not (a line each) and
/// where the field is used.</summary>
public sealed record TypeChangeRow(string Ref, string Module, string Model, string Field, string From, string To, string Target, int Rows, int Fitting,
    int NotFitting, string Samples, string Usages);
