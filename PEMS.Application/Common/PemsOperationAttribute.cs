namespace PEMS.Application.Common;

/// <summary>
/// Exposes a service interface method to the definition engines as an operation (SCRUM-437). An operation is the pair <see cref="Model"/> (the business model: "WorkRequest") and
/// <see cref="Action"/> (what is done to it: "Submit"); an action definition names the pair in two separate properties, so a designer picks a model and then one of its actions.
/// <see cref="Permission"/> ("Module.Action", null = any signed-in user) is checked by the code; the service keeps every business rule. <see cref="Roles"/> (comma-separated, SCRUM-773)
/// limits the operation to those roles as well, for the administrator-only settings pages whose old controller was guarded by <c>[Authorize(Roles = ...)]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PemsOperationAttribute(string model, string action, string? permission = null) : Attribute
{
    public string Model { get; } = model;
    public string Action { get; } = action;
    public string? Permission { get; } = permission;

    /// <summary>Comma-separated roles; when set, the caller must hold at least one of them (checked by the code, a definition cannot widen it).</summary>
    public string? Roles { get; init; }
}

/// <summary>
/// SCRUM-767: what an operation answers when it has a text of its own in both languages: the reason of a refusal, or what a success says instead of the action's standard text. A plain
/// <c>(bool Success, string? Error)</c> is one with a text in one language (shown as it is in both).
/// </summary>
/// <param name="Message">The text in English; null on a success that says nothing more.</param>
/// <param name="MessageFa">The text in Persian; null when there is only the one text.</param>
public sealed record OperationAnswer(bool Success, string? Message = null, string? MessageFa = null)
{
    /// <summary>The reason of a refusal; null on a success.</summary>
    public string? Error => Success ? null : Message;

    public void Deconstruct(out bool success, out string? error) => (success, error) = (Success, Error);

    public static implicit operator OperationAnswer((bool Success, string? Error) answer) => new(answer.Success, answer.Success ? null : answer.Error);
}
