using System.Collections;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1321: the two shapes of module code in the home PEMS.Web/Functions/<Module>/ (guideline 10 section 4a): a named query that lists objects (the rows of a data source, choices
// or a form's values) and a named function that an action calls, each declaring in its code the permission it needs (ICodePermission, as the attribute of an old service operation did).
// The answer of a command is turned into the function's answer the way operation.invoke turned a service's answer into an action's outcome.

/// <summary>A named query whose rows are the objects <see cref="ReadAsync"/> lists (<see cref="NamedRows.Answer"/>: the grid's quick search and column filters are applied to them).</summary>
public abstract class NamedListQuery : INamedQuery, ICodePermission
{
    public abstract string Name { get; }

    /// <summary>The permission the query needs (<c>"Module.Action"</c>, null: any signed-in user).</summary>
    protected abstract string? Right { get; }

    public string? Permission(IReadOnlyDictionary<string, object?> input) => Right;

    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
    {
        IEnumerable? items;
        try { items = await ReadAsync(call, ct); }
        catch (NamedArgException) { items = null; }   // an argument that does not fit gives no rows, as a read operation that refused its input
        return NamedRows.Answer(items, call);
    }

    protected abstract Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct);

    /// <summary>An object of a class the call's scope does not register (module code of the home), made with the scope's services.</summary>
    protected static T Make<T>(NamedQueryCall call) where T : class => ModuleObjects.Create<T>(call.Services);

    /// <summary>The argument <paramref name="name"/> of the query as <typeparamref name="T"/> (a missing or unfit value gives no rows).</summary>
    protected static T Arg<T>(NamedQueryCall call, string name) => NamedArgs.Get<T>(call.Args, name);

    /// <summary>The optional argument <paramref name="name"/>, or <paramref name="fallback"/> when it is not given.</summary>
    protected static T Arg<T>(NamedQueryCall call, string name, T fallback) => NamedArgs.Get(call.Args, name, fallback);
}

/// <summary>A named function that an action calls (<c>function.call</c>), with the answers of the old service operations turned into its answer.</summary>
public abstract class NamedCommand : INamedFunction, ICodePermission
{
    public abstract string Name { get; }

    /// <summary>The permission the function needs (<c>"Module.Action"</c>, null: any signed-in user).</summary>
    protected abstract string? Right { get; }

    public virtual string? Permission(IReadOnlyDictionary<string, object?> input) => Right;

    public abstract Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct);

    /// <summary>An object of a class the call's scope does not register (module code of the home), made with the scope's services.</summary>
    protected static T Make<T>(NamedFunctionCall call) where T : class => ModuleObjects.Create<T>(call.Services);

    /// <summary>The argument <paramref name="name"/> of the call as <typeparamref name="T"/> (<see cref="NamedArgs.Get{T}(IReadOnlyDictionary{string, object?}, string)"/>).</summary>
    protected static T Arg<T>(NamedFunctionCall call, string name) => NamedArgs.Get<T>(call.Record, name);

    /// <summary>The optional argument <paramref name="name"/>, or <paramref name="fallback"/> when it is not given.</summary>
    protected static T Arg<T>(NamedFunctionCall call, string name, T fallback) => NamedArgs.Get(call.Record, name, fallback);

    /// <summary>SCRUM-1320: the input of the call as posted text (<see cref="NamedArgs.Texts"/>), for code that reads its values as a write operation did.</summary>
    protected static IReadOnlyDictionary<string, string?> Texts(NamedFunctionCall call) => NamedArgs.Texts(call.Record);

    /// <summary>SCRUM-1320: the uploaded files of the call (<c>file:field</c> arguments), by argument name.</summary>
    protected static IReadOnlyDictionary<string, NamedFunctionFile> Files(NamedFunctionCall call) => NamedArgs.Files(call.Record);

    /// <summary>A refusal with the code's own text (one language when the code had one, shown as it was), or the generic refusal.</summary>
    protected static NamedFunctionResult Refused(string? text)
        => text is null ? NamedFunctionResult.Refused("The operation was refused.", "عملیات پذیرفته نشد.") : NamedFunctionResult.Refused(text, text);

    /// <summary>The answer <c>(Success, Error)</c> of a command: done, or refused with its error.</summary>
    protected static NamedFunctionResult Answer(bool success, string? error) => success ? NamedFunctionResult.Done : Refused(error);

    /// <summary>The answer <c>(Success, Error)</c> of a command as one value.</summary>
    protected static NamedFunctionResult Answer((bool Success, string? Error) answer) => Answer(answer.Success, answer.Error);

    /// <summary>
    /// The answer <c>(Success, Error, Args, NewId)</c> of a guarded command: done (its error, when given, is the message; the new id is <c>{result}</c>), or refused with its error.
    /// </summary>
    /// <remarks>The error is a key of the shared resources when they know it (filled with <paramref name="args"/>), in both languages, as operation.invoke showed a result object.</remarks>
    protected static NamedFunctionResult Answer(NamedFunctionCall call, bool success, string? error, object?[]? args, int? newId)
    {
        var key = error ?? "The operation was refused.";
        var localizer = call.Services.GetService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>();
        string In(string culture)
        {
            var previous = System.Globalization.CultureInfo.CurrentUICulture;
            try { System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture); var s = localizer?[key, args ?? []]; return s is { ResourceNotFound: false } ? s.Value : key; }
            finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
        }
        if (!success) return NamedFunctionResult.Refused(In("en"), In("fa"));
        var done = error is null ? NamedFunctionResult.Done : new NamedFunctionResult(true, In("en"), In("fa"));
        return newId is { } id ? done with { Returned = new Dictionary<string, string?> { ["result"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture) } } : done;
    }

    /// <summary>A command with no answer (a service method that throws its refusal): done when it returns.</summary>
    protected static async Task<NamedFunctionResult> Run(Task work) { await work; return NamedFunctionResult.Done; }
}

/// <summary>
/// The objects of the module code of the home (PEMS.Web/Functions/&lt;Module&gt;/): the scope's own when the home's scan registered the class (a module service or a class of operations,
/// EngineRegistrations.ModuleClassTypes, SCRUM-1319), else made with the scope's services, and a parameter that is itself module code of the home is found or made the same way (a parameter
/// that is neither takes its default value).
/// </summary>
public static class ModuleObjects
{
    private const string Home = "PEMS.Web.Functions.";
    private const int MaxDepth = 8;

    public static T Create<T>(IServiceProvider services) where T : class => (T)Create(typeof(T), services, 0);

    private static object Create(Type type, IServiceProvider services, int depth)
    {
        if (services.GetService(type) is { } registered) return registered;   // train 7: one instance per scope for a class the home registers
        if (depth > MaxDepth) throw new InvalidOperationException($"The module objects of {type.Name} nest too deep.");
        var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var values = ctor.GetParameters().Select(p =>
            services.GetService(p.ParameterType)
            ?? (IsHome(p.ParameterType) ? Create(p.ParameterType, services, depth + 1)
                : p.HasDefaultValue ? p.DefaultValue
                : throw new InvalidOperationException($"{type.Name} needs {p.ParameterType.Name}, which is not registered."))).ToArray();
        return ctor.Invoke(values);
    }

    private static bool IsHome(Type type) => type.IsClass && !type.IsAbstract && type.Namespace?.StartsWith(Home, StringComparison.Ordinal) == true;
}
