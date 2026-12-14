namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1321: the permission a named function (<see cref="INamedFunction"/>) or a named query (<see cref="INamedQuery"/>) asks in its code, as the attribute of an old service operation did:
/// <c>"Module.Action"</c>, or null for any signed-in user. The code decides it, never the definition that calls it, so an edited definition cannot widen it. <paramref name="input"/> is what the
/// call is given (the arguments by name), for a function whose right depends on what it is asked to do (a receipt or an adjustment of stock). A named query that declares it reads with this
/// permission instead of <c>{name}.read</c>; a named function that declares it may be called by an action (<c>function.call</c>), one that does not may not.
/// </summary>
public interface ICodePermission
{
    string? Permission(IReadOnlyDictionary<string, object?> input);
}
