namespace PEMS.Application.Interfaces;

/// <summary>A file an operation produced (an image, a label sheet, a CSV): served by the file host or downloaded by an action; Success false is a refusal with the Error.</summary>
/// <remarks>SCRUM-1325: kept here (it was declared with IBarcodeOperations) because module code outside the barcode area answers with it too.</remarks>
public sealed record BarcodeFileResult(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);
