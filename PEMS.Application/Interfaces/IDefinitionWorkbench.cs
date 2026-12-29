namespace PEMS.Application.Interfaces;

/// <summary>The definition workbench as operations: create a definition, save a draft, validate, publish, roll back and discard, addressed by the kind, key and
/// app of the definition (a <c>reference</c> is the text <c>appKey:kind:key</c>, what the workbench list uses as the id of a row). The stored pages and forms
/// of the workbench run these through the one operation handler, so the designers are ordinary definitions over the definition store (no compiled
/// designer).</summary>
public interface IDefinitionWorkbench
{
    [PEMS.Application.Common.PemsOperation("Definition", "Create", "Definitions.Create")]
    Task<(bool Success, string? Error)> CreateAsync(string kind, string key, string? appKey, string titleEn, string titleFa, string payloadJson,
        string? changeSummary, string actor);

    [PEMS.Application.Common.PemsOperation("Definition", "SaveDraft", "Definitions.Edit")]
    Task<PEMS.Application.Common.OperationAnswer> SaveDraftAsync(string kind, string key, string? appKey, string payloadJson, string? changeSummary,
        string actor);

    [PEMS.Application.Common.PemsOperation("Definition", "Validate", "Definitions.Edit")]
    Task<PEMS.Application.Common.OperationAnswer> ValidateAsync(string reference, string actor);

    /// <summary>Publishes the draft of a definition; <paramref name="withFlows"/>: of a model and its workflows.</summary>
    [PEMS.Application.Common.PemsOperation("Definition", "Publish", "Definitions.Approve")]
    Task<PEMS.Application.Common.OperationAnswer> PublishAsync(string reference, string actor, bool? withFlows = null);

    [PEMS.Application.Common.PemsOperation("Definition", "DiscardDraft", "Definitions.Edit")]
    Task<PEMS.Application.Common.OperationAnswer> DiscardDraftAsync(string reference, string actor);

    // ---- the generic definition editor

    /// <summary>The open draft of <paramref name="reference"/> (otherwise its published version) as one row for the raw JSON form: ref, kind, key, appKey,
    /// payload (indented), isDraft, changeSummary.</summary>
    [PEMS.Application.Common.PemsOperation("Definition", "Draft", "Definitions.View")]
    Task<List<DefinitionDraftRow>> DraftAsync(string reference);

    /// <summary>Republishes the shipped payload of a shipped definition (the customer's version stays in the history); a definition the product does not ship
    /// is refused.</summary>
    [PEMS.Application.Common.PemsOperation("Definition", "ResetToShipped", "Definitions.Approve")]
    Task<PEMS.Application.Common.OperationAnswer> ResetToShippedAsync(string reference, string actor);
}

/// <summary>The payload of a definition for the raw JSON form of the editor; the field names of the form are these names in camel case.</summary>
public sealed record DefinitionDraftRow(string Ref, string Kind, string Key, string AppKey, string Payload, bool IsDraft, string? ChangeSummary,
    string Fixed = "");
