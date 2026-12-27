using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The permissions the conditions of a definition ask about (<c>hasPermission</c>, the permission of a part) and the roles hold, each asked once. It lets
/// nobody in: a part of an answer is shown or left out by it, and a run is refused by its gate (<see cref="IAccessGate{TRequest}"/>).
/// </summary>
public static class HeldPermissions
{
    public static IEnumerable<string> AskedBy(IEnumerable<string?> expressions, IReadOnlyCollection<string>? roots = null)
        => expressions.OfType<string>().SelectMany(e => ExpressionCompiler.TryCompile(e, out var compiled, out _, roots) ? compiled!.Permissions : []);

    public static async Task<IReadOnlyCollection<string>> OfAsync(IServiceProvider services, IEnumerable<string> asked, IReadOnlyCollection<string> roles,
        CancellationToken ct = default)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var one in asked.Where(a => a.Contains('.')).Distinct(StringComparer.Ordinal))
            if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(one, roles, ct)) held.Add(one);
        return held;
    }
}
