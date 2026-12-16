using PEMS.Application.Common;

namespace PEMS.Application.Interfaces;

public sealed record DccIncomingAnswer(bool Success, string? Error, int NewId);
public sealed record DccChoice(string Value, string Label);
