namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250, design §3.1, §3.1a, §3.4d): the designers of the redesign kinds as operations, so the model designer, the workflow designer and the module page are stored pages,
/// forms and actions over them (no compiled designer). A definition is addressed by <c>reference</c> (<c>appKey:kind:key</c>, the key a slug address such as <c>m.x</c>). Every name is a slug made from
/// the English name and unique among its siblings only; an edit goes to the open draft (opened when there is none) through the definition service, as the other designers do.
/// The slug lists of a definition are named by <c>list</c>: <c>fields</c> and <c>choices</c> (of the field <c>item</c>) of a model.
/// </summary>
public interface IKindDesigner
{
    /// <summary>The items of a slug list of the draft (otherwise the published version) as rows for a designer grid; <c>rowId</c> is the row id the generic move and remove actions take.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugItems", "Definitions.View")]
    Task<List<SlugItemRow>> SlugItemsAsync(string reference, string list, string? item = null);

    /// <summary>The values of one item of a slug list for the designers' forms (<c>slug</c> empty: a new item): the module and model slugs of the reference, and the slugs of its siblings in the draft (<c>taken</c>).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugItem", "Definitions.View")]
    Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null);

    /// <summary>The items of a slug list as choices (value = slug, label = the title in the language of the request).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SlugOptions", "Definitions.View")]
    Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null);

    /// <summary>Every model as a choice for a lookup (value = its address <c>m.x</c>).</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "ModelOptions", "Definitions.View")]
    Task<List<SlugOption>> ModelOptionsAsync(string? culture = null);

    /// <summary>Retires the item of a designer row (a published field is retired, never removed: its column stays), or brings a retired one back.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "RetireRow", "Definitions.Edit")]
    Task<(bool Success, string? Error)> RetireRowAsync(string rowId, string actor);

    /// <summary>
    /// Adds a field to a model draft (<paramref name="self"/> empty) or edits the field <paramref name="self"/>. The slug is made from the English name when it is empty and is unique among the model's
    /// fields; a published field keeps its slug and its type. Every value the form leaves empty is removed from the field.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveModelField", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string type, string? maxLength, string? precision, string? scale,
        string? required, string? defaultValue, string? target, string? formula, string? readRoles, string? writeRoles, string? helpEn, string? helpFa, string actor);

    /// <summary>Adds a choice to the field <paramref name="item"/> of a model draft (<paramref name="self"/> empty) or renames the choice <paramref name="self"/>; the slug is unique among the field's choices.</summary>
    [PEMS.Application.Common.PemsOperation("Designer", "SaveModelChoice", "Definitions.Edit")]
    Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn, string titleFa, string actor);
}

/// <summary>
/// SCRUM-1259: one item of a slug list as a designer row (the names in camel case are the grid columns). <c>Published</c>: the item is in the published version, so its slug is frozen and it is retired
/// rather than removed.
/// </summary>
public sealed record SlugItemRow(string RowId, int Index, string Slug, string En, string Fa, string Type, string Size, bool Required, string Default, string Target, string Formula,
    string Read, string Write, int Choices, bool Retired, bool Published, string Summary);

/// <summary>SCRUM-1259: the values of one slug item for a designer form (the form's field names are these names in camel case).</summary>
public sealed record SlugItemValues(string Ref, string Module, string Model, string Item, string Self, string Slug, string TitleEn, string TitleFa, string Taken,
    string Type, string MaxLength, string Precision, string Scale, string Required, string DefaultValue, string Target, string Formula, string ReadRoles, string WriteRoles, string HelpEn, string HelpFa);

/// <summary>SCRUM-1259: a choice of a designer select.</summary>
public sealed record SlugOption(string Value, string Label);
