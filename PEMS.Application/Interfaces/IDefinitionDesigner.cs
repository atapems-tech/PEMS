namespace PEMS.Application.Interfaces;

/// <summary>The designers as operations (page, form, action, data source, menu). The draft is opened when there is none; every edit goes through the definition
/// service (If-Match, kind validation at validate and publish), so a designer is a stored page and form over these operations, never a compiled
/// screen.</summary>
public interface IDefinitionDesigner
{
    [PEMS.Application.Common.PemsOperation("Designer", "SetValue", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetValueAsync(string reference, string pointer, string valueJson, string actor);

    /// <summary>Writes the inputs of one part of a definition into its open draft: <paramref name="valuesJson"/> is the posted fields of the part form (names
    /// to texts, see <see cref="PEMS.Application.Definitions.DefinitionParts"/>).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SavePart", "Definitions.Edit")]
    Task<PEMS.Application.Common.OperationAnswer> SavePartAsync(string reference, string pointer, string valuesJson, string actor);

    /// <summary>Removes the row a designer grid shows: <paramref name="rowId"/> is the <c>rowId</c> of the row (reference|pointer|index).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "RemoveRow", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RemoveRowAsync(string rowId, string actor);

    /// <summary>Moves the row a designer grid shows one place <c>up</c> or <c>down</c>.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "MoveRow", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveRowAsync(string rowId, string direction, string actor);

    [PEMS.Application.Common.PemsOperation("Designer", "AddFormField", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddFormFieldAsync(string reference, string name, string kind, string titleEn, string titleFa, string required,
        string actor);

    [PEMS.Application.Common.PemsOperation("Designer", "AddPageInstance", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddPageInstanceAsync(string reference, string region, string id, string component, string? optionsJson, string actor);

    /// <summary>An item of a menu: <c>{ key, parent, kind: link, order, title: { en, fa }, page }</c> at the end of <c>/items</c>.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "AddMenuItem", "Definitions.Edit")]
    Task<(bool Success, string? Error)> AddMenuItemAsync(string reference, string itemKey, string? parent, string titleEn, string titleFa, string page,
        int order, string actor);

    /// <summary>A new action definition that runs an operation: handler operation.invoke with model, action and the arguments; created as a definition,
    /// published through the workbench.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "CreateAction", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateActionAsync(string key, string? appKey, string model, string action, string? argsJson, string successEn,
        string successFa, string? redirect, string actor);

    // ---- the menu designer moves an item under another parent

    /// <summary>Moves the item <paramref name="itemKey"/> of a menu draft under <paramref name="parent"/> (empty = the top level) at the order
    /// <paramref name="order"/>.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "MoveMenuItem", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveMenuItemAsync(string reference, string itemKey, string? parent, int order, string actor);

    // ---- the page designer edits a component instance by its id, wherever it is

    /// <summary>Sets one option of the component instance <paramref name="instanceId"/> of a page draft (any region): the value is JSON (<c>"text"</c>,
    /// <c>12</c>, <c>true</c>, an object); an empty value removes the option.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SetInstanceOption", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetInstanceOptionAsync(string reference, string instanceId, string option, string? valueJson, string actor);

    /// <summary>Moves the component instance <paramref name="instanceId"/> of a page draft into <paramref name="region"/> at <paramref name="position"/> (0 =
    /// first; beyond the end = last): the same move a drag and drop on a canvas makes.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "MoveInstance", "Definitions.Edit")]
    Task<(bool Success, string? Error)> MoveInstanceAsync(string reference, string instanceId, string region, int position, string actor);

    // ---- the generic definition editor edits a value by its type, a fa/en text side by side, and reads the value it edits

    /// <summary>The value at <paramref name="pointer"/> of the draft (otherwise the published version) as one row for the editor's forms.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "Value", "Definitions.View")]
    Task<List<DefinitionValueRow>> ValueAsync(string reference, string pointer);

    /// <summary>Sets a single value without writing JSON: <paramref name="type"/> <c>text</c>, <c>number</c> (invariant culture), <c>yes-no</c> (true/false,
    /// yes/no, 1/0) or <c>empty</c> (removes the property).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SetScalar", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetScalarAsync(string reference, string pointer, string? value, string type, string actor);

    /// <summary>Sets a fa/en text in one step, both languages required; other languages already in the text are kept.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SetText", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SetTextAsync(string reference, string pointer, string textEn, string textFa, string actor);
}

/// <summary>A value of a definition for the editor's forms; the field names of the forms are these names in camel case.</summary>
public sealed record DefinitionValueRow(string Ref, string Pointer, string Back, string Type, string Value, string Text, string TextEn, string TextFa,
    string Fixed = "", string Whole = "");
