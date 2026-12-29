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

    /// <summary>What publishing the draft changes, a sentence a line; empty when there is nothing to publish.</summary>
    [PemsOperation("Designer", "PublishSummary", "Definitions.View")]
    Task<List<PublishSummary>> PublishSummaryAsync(string reference, string? culture = null);

    // ---- the lists of a model and a workflow whose items have a slug

    /// <summary>The items of a slug list of the draft (otherwise the published version) as rows for a designer grid; <c>rowId</c> is the row id the generic
    /// move and remove actions take.</summary>
    [PemsOperation("Designer", "SlugItems", "Definitions.View")]
    Task<List<SlugItemRow>> SlugItemsAsync(string reference, string list, string? item = null);

    /// <summary>The values of one item of a slug list for the designers' forms (<c>slug</c> empty: a new item): the module and model slugs of the reference,
    /// and the slugs of its siblings in the draft (<c>taken</c>).</summary>
    [PemsOperation("Designer", "SlugItem", "Definitions.View")]
    Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null, string? culture = null);

    /// <summary>The items of a slug list as choices (value = slug, label = the title in the language of the request).</summary>
    [PemsOperation("Designer", "SlugOptions", "Definitions.View")]
    Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null);

    /// <summary>Every model as a choice for a lookup (value = its address <c>m.x</c>).</summary>
    [PemsOperation("Designer", "ModelOptions", "Definitions.View")]
    Task<List<SlugOption>> ModelOptionsAsync(string? culture = null);

    /// <summary>Adds a field to a model draft (<c>Self</c> empty) or edits the field <c>Self</c>.</summary>
    [PemsOperation("Designer", "SaveModelField", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, ModelFieldInput input, string actor);

    /// <summary>Adds a choice to the field <paramref name="item"/> of a model draft (<paramref name="self"/> empty) or renames the choice
    /// <paramref name="self"/>; the slug is unique among the field's choices.</summary>
    [PemsOperation("Designer", "SaveModelChoice", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn, string titleFa,
        string actor, string? value = null);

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
    /// (the form).</summary>
    [PemsOperation("Designer", "ModuleRights", "Definitions.View")]
    Task<List<RightRow>> ModuleRightsAsync(string module, string? permission = null, string? culture = null);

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
    /// row); what the rows read and what the form saves follow.</summary>
    [PemsOperation("Designer", "AddLine", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddLineAsync(string reference, string pointer, string field, string actor);

    /// <summary>How a column or a form field (<paramref name="row"/>: <c>reference|pointer|index</c>) is shown: the values of its form; an empty name is the
    /// name of the field.</summary>
    [PemsOperation("Designer", "Line", "Definitions.View")]
    Task<List<LineValues>> LineAsync(string row);

    /// <summary>Saves the heading and the width (a column) or the label and whether it is wide (a form field); a line with nothing of its own is the name of
    /// the field again.</summary>
    [PemsOperation("Designer", "SaveLine", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveLineAsync(string row, string? titleEn, string? titleFa, int? width, string? wide, string actor);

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

/// <summary>One item of a slug list as a row of the designer (the names in camel case are the columns of the list).</summary>
public sealed record SlugItemRow(string RowId, int Index, string Slug, string En, string Fa, bool Retired, bool Published);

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
    public string ChoicesOf { get; init; } = "";
    public string ChoicesModule { get; init; } = "";
    public string ChoicesModel { get; init; } = "";
    public string ChoicesField { get; init; } = "";
}

/// <summary>A choice of a field; <c>Number</c> is <c>true</c> when the field keeps the <c>Value</c> of the choice as a number.</summary>
public sealed record ChoiceItemValues(string Value, string Number) : SlugItemValues;

public sealed record StatusItemValues(string Initial, string Final, string Tone) : SlugItemValues;

/// <summary>A step of a workflow for its form: its condition as rows, or as text when rows cannot say it, and its effects as sentences.</summary>
public sealed record TransitionItemValues(string From, string To, string Roles, string ConditionText, string ConditionMatch, string ConditionRows,
    string Effects) : SlugItemValues;

/// <summary>A choice of a designer select.</summary>
public sealed record SlugOption(string Value, string Label);

/// <summary>A part that is only read, as a card of a card list: <c>Key</c> is its pointer or slug, <c>Title</c> its name and value, <c>Subtitle</c> the
/// reason.</summary>
public sealed record ReadOnlyCard(string Key, string Title, string Subtitle)
{
    public string Icon => "bi-lock";
    public bool Muted => true;
}

/// <summary>The model a part is taken from, and its module; <c>Title</c> is its name in the language of the reader.</summary>
public sealed record BorrowedFrom(string Key, string Module, string Title);

/// <summary>The values of the publish form: the definition, how many changes there are, and the changes as text.</summary>
public sealed record PublishSummary(string Ref, string Module, string Model, int Count, string Changes);

/// <summary>A column of a list or a field of a form: <c>Part</c> is list or form, <c>View</c> the list or form it is in.</summary>
public sealed record LineValues(string Row, string Module, string Model, string Part, string View, string Name, string TitleEn, string TitleFa, string Width,
    string Wide);

/// <summary>What a type change does: the types, the rows of the table, how many values fit the new type and how many do not, some that do not (a line each) and
/// where the field is used.</summary>
public sealed record TypeChangeRow(string Ref, string Module, string Model, string Field, string From, string To, string Target, int Rows, int Fitting,
    int NotFitting, string Samples, string Usages);
