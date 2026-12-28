namespace PEMS.Application.Common;

/// <summary>Exposes a service interface method to the definition engines as an operation. An operation is the pair <see cref="Model"/> (the business model:
/// "WorkRequest") and <see cref="Action"/> (what is done to it: "Submit").</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PemsOperationAttribute(string model, string action, string? permission = null) : Attribute
{
    public string Model { get; } = model;
    public string Action { get; } = action;
    public string? Permission { get; } = permission;

    /// <summary>Comma-separated roles; when set, the caller must hold at least one of them (checked by the code, a definition cannot widen it).</summary>
    public string? Roles { get; init; }
}

/// <summary>What an operation answers when it has a text of its own in both languages: the reason of a refusal, or what a success says instead of the action's
/// standard text.</summary>
public sealed record OperationAnswer(bool Success, string? Message = null, string? MessageFa = null)
{
    public string? Error => Success ? null : Message;

    public void Deconstruct(out bool success, out string? error) => (success, error) = (Success, Error);

    public static implicit operator OperationAnswer((bool Success, string? Error) answer) => new(answer.Success, answer.Success ? null : answer.Error);
}
