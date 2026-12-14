using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1318 (W0-1): the home of the named functions (<see cref="INamedFunction"/>, design §3.5), the one place where code may name a module. A module's functions are
/// written in <c>PEMS.Web/Functions/&lt;Module&gt;/</c> (namespace <c>PEMS.Web.Functions.&lt;Module&gt;</c>, the folder the module key in PascalCase: <c>part-catalogue</c> is
/// <c>PartCatalogue</c>), each named with its module first (<c>warehouse.post-inventory</c>). This scan registers every concrete function of that namespace, scoped (a
/// function runs on the services of the transition's scope), in the order of their full names, so no module adds a line here or in Program.cs. The module guard classifies
/// the folder as "module function" (tools/module-guard/guard.py): module names are allowed there only, and the pull request declares <c>engine-change: SCRUM-n</c>.
/// </summary>
public static partial class EngineRegistrations
{
    /// <summary>The namespace of the home: a function in it or below it is registered by <c>AddFunctions</c>.</summary>
    public const string FunctionNamespace = "PEMS.Web.Functions";

    static partial void AddFunctions(IServiceCollection services)
    {
        foreach (var type in ModuleFunctionTypes(typeof(EngineRegistrations).Assembly, FunctionNamespace))
            services.AddScoped(typeof(INamedFunction), type);
        // SCRUM-1321: the named queries of the home (read through the request's scope they are given, so one instance serves every request), the action that calls a function by its name,
        // and the choices of a query
        foreach (var type in ModuleQueryTypes(typeof(EngineRegistrations).Assembly, FunctionNamespace))
            services.AddSingleton(typeof(INamedQuery), type);
        services.AddSingleton<IActionHandler, FunctionCallAction>();
        services.AddSingleton<IDataSourceProvider, ComputedOptionsProvider>();
    }

    /// <summary>
    /// SCRUM-1321: the concrete, non-generic classes of <paramref name="assembly"/> that implement <see cref="INamedQuery"/> in the namespace <paramref name="ns"/> or below it, ordered by their
    /// full names (the named queries of the home, as <see cref="ModuleFunctionTypes"/> finds the functions).
    /// </summary>
    public static IReadOnlyList<Type> ModuleQueryTypes(System.Reflection.Assembly assembly, string ns)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Select(t => t!).ToArray(); }
        return types
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(INamedQuery).IsAssignableFrom(t)
                        && t.Namespace is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The concrete, non-generic classes of <paramref name="assembly"/> that implement <see cref="INamedFunction"/> in the namespace <paramref name="ns"/> or below it, ordered by
    /// their full names.
    /// </summary>
    public static IReadOnlyList<Type> ModuleFunctionTypes(System.Reflection.Assembly assembly, string ns)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Select(t => t!).ToArray(); }
        return types
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(INamedFunction).IsAssignableFrom(t)
                        && t.Namespace is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }
}
