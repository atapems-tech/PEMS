namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1320: a <b>named action</b>, the write side of a named query: what a form or a button does that no model write, rule or flow can say, run from an action definition
/// <c>{ "kind": "handler", "handler": "named-action", "parameters": { "action": "tasks.rank" } }</c> (a named function runs inside a flow transition; a named action is not bound to one).
/// It is written in the module's folder of the function home (<c>PEMS.Web/Functions/&lt;Module&gt;/</c>), named with its module first, and registered by the same scan.
/// <see cref="Permission"/> and <see cref="Roles"/> are checked by the engine before it runs (a definition cannot widen them); the action keeps every business rule of the write it replaces.
/// </summary>
public interface INamedAction
{
    /// <summary>The name an action definition calls: lowercase slugs joined by dots, the module first (<c>tasks.rank</c>).</summary>
    string Name { get; }

    /// <summary>The permission that runs it (<c>Module.Action</c>), as the code sets it; null = any signed-in user.</summary>
    string? Permission { get; }

    /// <summary>Roles one of which the caller must hold as well; null = none required.</summary>
    IReadOnlyCollection<string>? Roles => null;

    Task<NamedFunctionResult> RunAsync(NamedActionCall call, CancellationToken ct);
}

/// <summary>
/// What a named action is given: the posted values (field name to text), who runs it (user name, roles, culture) and the uploaded files by field name. <paramref name="Services"/> is the scope
/// of the request.
/// </summary>
public sealed record NamedActionCall(IReadOnlyDictionary<string, string?> Values, IReadOnlyCollection<string> Roles, string? UserName, string Culture, IServiceProvider Services,
    IReadOnlyDictionary<string, NamedActionFile>? Files = null);

/// <summary>An uploaded file of a named action: the field it came in, its name as the browser sent it, and its bytes.</summary>
public sealed record NamedActionFile(string Field, string FileName, byte[] Bytes);
