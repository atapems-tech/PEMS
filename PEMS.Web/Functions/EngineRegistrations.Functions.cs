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
        // SCRUM-1319 (G-NF): the other module code of the home, each class scoped as itself and as each contract of PEMS.Application it implements (one instance per scope)
        foreach (var type in ModuleClassTypes(typeof(EngineRegistrations).Assembly, FunctionNamespace))
        {
            services.AddScoped(type);
            foreach (var contract in ModuleContracts(type))
                services.AddScoped(contract, sp => sp.GetRequiredService(type));
        }
        // SCRUM-1320: the named queries and actions of the home, by the same scan (each reads and writes through its call's Services, so one instance serves every request);
        // the choices of a query and the handler that runs an action are the two generic pieces they need
        foreach (var type in ModuleTypes(typeof(EngineRegistrations).Assembly, FunctionNamespace, typeof(INamedQuery)))
            services.AddSingleton(typeof(INamedQuery), type);
        foreach (var type in ModuleTypes(typeof(EngineRegistrations).Assembly, FunctionNamespace, typeof(INamedAction)))
            services.AddSingleton(typeof(INamedAction), type);
        services.AddSingleton<IDataSourceProvider, ComputedOptionsProvider>();
        services.AddSingleton<IActionHandler, NamedActionHandler>();
    }

    /// <summary>
    /// SCRUM-1319 (G-NF): the module classes of the home that are no named function: a class whose public methods carry <c>[PemsOperation]</c> (the operation engine runs them for
    /// <c>operation.invoke</c>, <c>operation</c>, <c>operation-options</c> and <c>operation-file</c>, see <see cref="OperationCatalog.Scan"/>), or a module service that implements a
    /// contract of <c>PEMS.Application</c>. Public, concrete, non-generic, top-level classes in <paramref name="ns"/> or below it, ordered by their full names; a record of rows (which
    /// has neither) is not one.
    /// </summary>
    public static IReadOnlyList<Type> ModuleClassTypes(System.Reflection.Assembly assembly, string ns)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Select(t => t!).ToArray(); }
        return types
            .Where(t => IsModuleClass(t, ns) && !typeof(INamedFunction).IsAssignableFrom(t) && (HasOperations(t) || ModuleContracts(t).Count > 0))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>SCRUM-1319: a public, concrete, non-generic, top-level class in the namespace <paramref name="ns"/> or below it.</summary>
    public static bool IsModuleClass(Type t, string ns)
        => t is { IsClass: true, IsAbstract: false, IsPublic: true, ContainsGenericParameters: false } && t.Namespace is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal));

    /// <summary>SCRUM-1319: whether a public instance method declared by <paramref name="t"/> carries <c>[PemsOperation]</c>.</summary>
    public static bool HasOperations(Type t)
        => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Any(m => m.IsDefined(typeof(PEMS.Application.Common.PemsOperationAttribute), false));

    /// <summary>
    /// SCRUM-1319: the contracts a module class of the home is registered as: its interfaces of <c>PEMS.Application</c>, except the named function and the named query (they have
    /// their own lists and lifetimes).
    /// </summary>
    public static IReadOnlyList<Type> ModuleContracts(Type t)
        => t.GetInterfaces().Where(i => i.Namespace is { } n && n.StartsWith("PEMS.Application", StringComparison.Ordinal) && i != typeof(INamedFunction) && i != typeof(INamedQuery)).ToList();

    /// <summary>
    /// The concrete, non-generic classes of <paramref name="assembly"/> that implement <see cref="INamedFunction"/> in the namespace <paramref name="ns"/> or below it, ordered by
    /// their full names.
    /// </summary>
    public static IReadOnlyList<Type> ModuleFunctionTypes(System.Reflection.Assembly assembly, string ns) => ModuleTypes(assembly, ns, typeof(INamedFunction));

    /// <summary>SCRUM-1320: the concrete, non-generic classes of <paramref name="assembly"/> that implement <paramref name="contract"/> in the namespace <paramref name="ns"/> or below it, by full name.</summary>
    public static IReadOnlyList<Type> ModuleTypes(System.Reflection.Assembly assembly, string ns, Type contract)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Select(t => t!).ToArray(); }
        return types
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && contract.IsAssignableFrom(t)
                        && t.Namespace is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }
}
