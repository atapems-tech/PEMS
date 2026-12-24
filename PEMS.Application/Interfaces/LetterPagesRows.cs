namespace PEMS.Application.Interfaces;

public sealed record LetterFileResult(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);
