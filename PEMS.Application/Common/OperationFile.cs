namespace PEMS.Application.Common;

/// <summary>A file chosen on a form, as an operation receives it (the name the user's computer gave it, its content type and its bytes).</summary>
public sealed record OperationFile(string FileName, string? ContentType, byte[] Bytes);
