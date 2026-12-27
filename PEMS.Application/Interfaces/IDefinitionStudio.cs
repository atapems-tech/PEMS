using PEMS.Application.Common;

namespace PEMS.Application.Interfaces;

/// <summary>
/// what the graphical editor of a model and a flow does beside the designers (<see cref="IKindDesigner"/>, <see cref="IDefinitionDesigner"/>): it puts, adds
/// and takes things in the draft of <c>appKey:kind:key</c>, takes the last step back and says what a publish changes. No kind or definition is named by the
/// pages' code: the forms and actions of the pages run these operations.
/// </summary>
public interface IDefinitionStudio
{
    /// <summary>Puts an item of a list (<c>rowId</c>: <c>reference|pointer|index</c>) at the place <paramref name="to"/>, counted from 0.</summary>
    [PemsOperation("Designer", "MoveTo", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveToAsync(string rowId, int to, string actor);

    /// <summary>
    /// Takes an item of a slug list out of the draft. One that is published stays, because records may use it: it is no longer offered, and the same again
    /// brings it back. With a status go the steps that only lead from or to it.
    /// </summary>
    [PemsOperation("Designer", "RemoveItem", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RemoveItemAsync(string reference, string list, string slug, string actor);

    /// <summary>A new status and the step that leads to it from the status <paramref name="after"/>, in one save.</summary>
    [PemsOperation("Designer", "SaveNextStatus", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveNextStatusAsync(string reference, string after, string titleEn, string titleFa, string? final, string? tone,
        string stepEn, string stepFa, string? roles, string actor);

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

    /// <summary>Takes the last saved step of the open draft back.</summary>
    [PemsOperation("Designer", "UndoDraft", "Definitions.Edit")]
    Task<(bool Success, string? Error)> UndoDraftAsync(string reference, string actor);

    /// <summary>What publishing the draft changes, a sentence a line; empty when there is nothing to publish.</summary>
    [PemsOperation("Designer", "PublishSummary", "Definitions.View")]
    Task<List<PublishSummary>> PublishSummaryAsync(string reference, string? culture = null);

    /// <summary>What another type means for the data of a published field, counted in its table (<see cref="IFieldTypeChanges"/>); <paramref name="target"/> is
    /// the model a lookup points to.</summary>
    [PemsOperation("Designer", "TypeChange", "Definitions.View")]
    Task<List<TypeChangeRow>> TypeChangeAsync(string reference, string field, string to, string? target = null);

    /// <summary>Whether a published field may get the type <paramref name="to"/>; changes nothing.</summary>
    [PemsOperation("Designer", "CheckTypeChange", "Definitions.Edit")]
    Task<(bool Success, string? Error)> CheckTypeChangeAsync(string reference, string field, string to, string? target = null);

    /// <summary>Gives a published field another type in the draft: <paramref name="values"/> is <c>convert</c> (what fits is converted, the old values are kept
    /// in an archive) or <c>empty</c>.</summary>
    [PemsOperation("Designer", "SaveTypeChange", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveTypeChangeAsync(string reference, string field, string to, string values, string actor, string? target = null);

    /// <summary>What nobody changes in the definition (<see cref="PEMS.Application.Definitions.ReadOnlyParts"/>), each with its value and the reason;
    /// <paramref name="pointer"/>: only at or under that place.</summary>
    [PemsOperation("Designer", "ReadOnlyParts", "Definitions.View")]
    Task<List<ReadOnlyCard>> ReadOnlyPartsAsync(string reference, string? pointer = null, string? culture = null);

    /// <summary>The fields every record of a model has (<see cref="PEMS.Application.Definitions.Slug.SystemColumns"/>).</summary>
    [PemsOperation("Designer", "BasicFields", "Definitions.View")]
    Task<List<ReadOnlyCard>> BasicFieldsAsync(string? culture = null);

    /// <summary>The model whose access this one takes (<c>access.of</c>); nothing when it says its own.</summary>
    [PemsOperation("Designer", "AccessSource", "Definitions.View")]
    Task<List<BorrowedFrom>> AccessSourceAsync(string reference, string? culture = null);
}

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
