namespace PEMS.Application.Interfaces;

/// <summary>
/// the designers of the redesign kinds as operations, so the model designer, the workflow designer and the module page are stored pages,
/// forms and actions over them (no compiled designer). A definition is addressed by <c>reference</c> (<c>appKey:kind:key</c>, the key a slug address such as
/// <c>m.x</c>). Every name is a slug made from the English name and unique among its siblings only; an edit goes to the open draft (opened when there is none)
/// through the definition service, as the other designers do. The slug lists of a definition are named by <c>list</c>: <c>fields</c> and <c>choices</c> (of the
/// field <c>item</c>) of a model; <c>statuses</c>, <c>transitions</c> and <c>effects</c> (of the transition <c>item</c>) of a workflow. A workflow belongs to
/// one model and has the model's key (<c>m.x</c>), so the fields a workflow names are its model's.
/// </summary>
public interface IKindDesigner
{
    /// <summary>The items of a slug list of the draft (otherwise the published version) as rows for a designer grid; <c>rowId</c> is the row id the generic
    /// move and remove actions take.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugItems", "Definitions.View")]
    Task<List<SlugItemRow>> SlugItemsAsync(string reference, string list, string? item = null);

    /// <summary>The values of one item of a slug list for the designers' forms (<c>slug</c> empty: a new item): the module and model slugs of the reference,
    /// and the slugs of its siblings in the draft (<c>taken</c>).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugItem", "Definitions.View")]
    Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null, string? culture = null);

    /// <summary>The items of a slug list as choices (value = slug, label = the title in the language of the request).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugOptions", "Definitions.View")]
    Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null);

    /// <summary>Every model as a choice for a lookup (value = its address <c>m.x</c>).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "ModelOptions", "Definitions.View")]
    Task<List<SlugOption>> ModelOptionsAsync(string? culture = null);


    /// <summary>
    /// Adds a field to a model draft (<paramref name="self"/> empty) or edits the field <paramref name="self"/>. The slug is made from the English name when it
    /// is empty and is unique among the model's fields; a published field keeps its slug. Every value the form leaves empty is removed from the field.
    /// <paramref name="choices"/> are the choices of a choice field in their order, one line each (<c>English | Persian | slug</c>); a choice left out is
    /// removed, or retired once it is published; null leaves them as they are. Another type (or a shorter size) of a published field needs
    /// <paramref name="values"/>: <c>convert</c> or <c>empty</c>, what becomes of the values there are (<see cref="IFieldTypeChanges"/> tells how many fit);
    /// the draft then declares it in <c>storage.changed</c>. Without <paramref name="type"/> a field keeps the type and target it has.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveModelField", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string? type,
        string? maxLength, string? precision, string? scale,
        string? required, string? defaultValue, string? target, string? formula, string? readRoles, string? writeRoles, string? helpEn, string? helpFa,
            string actor, string? choices = null, string? values = null);

    /// <summary>Adds a choice to the field <paramref name="item"/> of a model draft (<paramref name="self"/> empty) or renames the choice
    /// <paramref name="self"/>; the slug is unique among the field's choices.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveModelChoice", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn, string titleFa,
        string actor, string? value = null);

    // ---- the workflow designer: the status lifecycle of one model

    /// <summary>
    /// Creates the workflow of the model <paramref name="reference"/> (one per model): a workflow definition with the model's key and <c>{ slug, model,
    /// statuses: [], transitions: [] }</c>, and the model's draft names it (<c>workflow</c>). The slug is made from the English name when it is empty.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "CreateWorkflow", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateWorkflowAsync(string reference, string? slug, string titleEn, string titleFa, string actor);

    /// <summary>Adds a status to a workflow draft (<paramref name="self"/> empty) or edits the status <paramref name="self"/>; one status at most is the
    /// initial one (setting it clears the others).
    /// <paramref name="tone"/> is its colour in the picture, <c>auto</c> takes it away, null leaves it.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveWorkflowStatus", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveWorkflowStatusAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string? initial,
        string? final, string actor, string? tone = null);

    /// <summary>
    /// Adds a transition to a workflow draft (<paramref name="self"/> empty) or edits the transition <paramref name="self"/>: the statuses it leaves (comma
    /// separated slugs), the status it reaches, the roles that may run it and its condition (an expression over <c>record</c> and <c>user</c>). Its effects are
    /// kept.
    /// the condition may be given as <paramref name="conditionRows"/> instead (<see cref="PEMS.Application.Expressions.ConditionRows"/>), all of which hold or,
    /// with
    /// <paramref name="conditionMatch"/> <c>any</c>, one of them.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveWorkflowTransition", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveWorkflowTransitionAsync(string reference, string? self, string? slug, string titleEn, string titleFa,
        string fromStatuses, string toStatus, string? roles,
        string? condition, string actor, string? conditionMatch = null, string? conditionRows = null);

    /// <summary>
    /// Adds an effect to the transition <paramref name="item"/> of a workflow draft: <c>set-field</c> (field, value), <c>create-record</c> (model) or
    /// <c>notify</c> (roles, text in fa and en).
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "AddWorkflowEffect", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddWorkflowEffectAsync(string reference, string item, string kind, string? field, string? value, string? model,
        string? roles,
        string? textEn, string? textFa, string actor);

    // ---- the module page: a module's models, workflows and screens, its menu order, enabled flag and licence key

    /// <summary>The modules (or the one module <paramref name="module"/>) with their settings (draft first) and how many models, workflows and screens they
    /// hold.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "Modules", "Definitions.View")]
    Task<List<ModuleRow>> ModulesAsync(string? module = null, string? culture = null);

    /// <summary>The definitions of one kind (<c>model</c>, <c>workflow</c> or <c>screen</c>) whose key lies in the module <paramref name="module"/>.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "ModuleParts", "Definitions.View")]
    Task<List<ModulePartRow>> ModulePartsAsync(string module, string kind, string? culture = null);

    /// <summary>The values of the module forms: the module's settings (when <paramref name="module"/> is given), the slugs of every module and of the module's
    /// models.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "ModuleValues", "Definitions.View")]
    Task<List<ModuleValues>> ModuleValuesAsync(string? module = null);

    /// <summary>Creates a module (its slug unique system-wide, made from the English name when empty), switched on, with its menu order and licence
    /// key.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "CreateModule", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateModuleAsync(string? slug, string titleEn, string titleFa, string? order, string? license, string actor);

    /// <summary>Saves the name of a module and, in its draft, the enabled flag, the menu order and the licence key. The slug of a module does not
    /// change.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveModule", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModuleAsync(string module, string titleEn, string titleFa, string? enabled, string? order, string? license,
        string actor);

    /// <summary>Creates a model in the module (its slug unique within the module, made from the English name when empty), with no fields yet.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "CreateModel", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateModelAsync(string module, string? slug, string titleEn, string titleFa, string actor);

    /// <summary>Every right of the models, flows and screens of a module with the roles the module gives it to; <paramref name="permission"/> narrows it to one
    /// (the form).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "ModuleRights", "Definitions.View")]
    Task<List<RightRow>> ModuleRightsAsync(string module, string? permission = null, string? culture = null);

    /// <summary>Gives a right of the module to the roles of a comma separated list, in the draft of the module; an empty list takes it out of the
    /// module.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveRight", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveRightAsync(string module, string permission, string? roles, string actor);
}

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

/// <summary>
/// one item of a slug list as a designer row (the names in camel case are the grid columns). <c>Published</c>: the item is in the published version, so its
/// slug is frozen and it is retired rather than removed.
/// </summary>
public sealed record SlugItemRow(string RowId, int Index, string Slug, string En, string Fa, string Type, string Size, bool Required, string Default,
    string Target, string Formula,
    string Read, string Write, int Choices, bool Retired, bool Published, string Summary, string From = "", string To = "", string Roles = "",
        string Condition = "", int Effects = 0,
    bool Initial = false, bool Final = false);

/// <summary>
/// the values of one slug item for a designer form (the form's field names are these names in camel case). <c>Published</c> is <c>true</c> when the item is in
/// the published version, so the edit form freezes its slug (<c>slugFrozenWhen</c>); an item that is not published keeps following its English name.
/// <c>Condition</c> is a step's condition as it is written; <c>ConditionRows</c> the same as rows, or else <c>ConditionText</c>; <c>Effects</c> says what the
/// step does, a sentence a line. <c>FixedType</c> is the type of a field whose name and type come with the product, <c>FixedReason</c> says why.
/// <c>ChoicesOf</c> is the field (<c>module.model.field</c>) this one takes its choices from, with its parts for the address of its designer.
/// </summary>
public sealed record SlugItemValues(string Ref, string Module, string Model, string Item, string Self, string Slug, string TitleEn, string TitleFa,
    string Taken,
    string Type, string MaxLength, string Precision, string Scale, string Required, string DefaultValue, string Target, string Formula, string ReadRoles,
        string WriteRoles, string HelpEn, string HelpFa,
    string From = "", string To = "", string Roles = "", string Condition = "", string Initial = "", string Final = "", string Published = "",
    string Tone = "", string Choices = "", string ConditionText = "", string ConditionMatch = "all", string ConditionRows = "", string Effects = "",
        string Chosen = "", string Value = "", string Number = "",
    string FixedType = "", string FixedReason = "", string ChoicesOf = "", string ChoicesModule = "", string ChoicesModel = "", string ChoicesField = "");

/// <summary>A choice of a designer select.</summary>
public sealed record SlugOption(string Value, string Label);
