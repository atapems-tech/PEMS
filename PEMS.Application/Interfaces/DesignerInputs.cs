namespace PEMS.Application.Interfaces;

// What the forms of the designer post, one object for each part of a definition: the names are the names of the fields of the form in camel case.
// "Self" is the slug of the item that is edited, empty for a new one.

/// <summary>A field of a model. <c>Values</c> says what happens to the stored values when its type changes: <c>convert</c> or <c>empty</c>.</summary>
public sealed record ModelFieldInput(string? Self, string? Slug, string TitleEn, string TitleFa, string? Type = null, string? MaxLength = null,
    string? Precision = null, string? Scale = null, string? Required = null, string? DefaultValue = null, string? Target = null, string? Formula = null,
    string? ReadRoles = null, string? WriteRoles = null, string? HelpEn = null, string? HelpFa = null, string? Choices = null, string? Values = null);

/// <summary>A status of a workflow.</summary>
public sealed record WorkflowStatusInput(string? Self, string? Slug, string TitleEn, string TitleFa, string? Initial = null, string? Final = null,
    string? Tone = null);

/// <summary>A new status with the step that leads to it.</summary>
public sealed record NextStatusInput(string After, string TitleEn, string TitleFa, string StepEn, string StepFa, string? Final = null, string? Tone = null,
    string? Roles = null);

/// <summary>A step of a workflow. Its condition is given as rows (<c>ConditionMatch</c>, <c>ConditionRows</c>) or as text.</summary>
public sealed record WorkflowTransitionInput(string? Self, string? Slug, string TitleEn, string TitleFa, string? From = null, string? To = null,
    string? Roles = null, string? ConditionText = null, string? ConditionMatch = null, string? ConditionRows = null);

/// <summary>An effect of the step <c>Item</c>. <c>set-field</c> writes <c>Own</c>, rows of the record itself; <c>create-record</c> and <c>update-records</c>
/// write <c>Theirs</c>, rows of the model <c>Target</c>, one of which may say which field points to this record; <c>notify</c> tells <c>Roles</c>.</summary>
public sealed record WorkflowEffectInput(string Item, string Kind, string? Own = null, string? Target = null, string? Theirs = null, string? Roles = null,
    string? TextEn = null, string? TextFa = null);
