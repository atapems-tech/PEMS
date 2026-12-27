namespace PEMS.Web.Configuration;

/// <summary>The upload limit the uploader component shows: the same setting the upload guard enforces.</summary>
public sealed record UploadLimits(int MaxFileSizeMb) : PEMS.UI.Components.IUploadLimits;
