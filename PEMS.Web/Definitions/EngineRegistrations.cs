namespace PEMS.Web.Definitions;

/// <summary>The registration seam of the model engines, so that no engine slice edits Program.cs. Program.cs calls the three phases where the lines they
/// replace stood, so every service keeps its place among the others of its type (the order of IEnumerable&lt;T&gt;: the global search lists its providers in
/// it, and the host starts its hosted services in it).</summary>
public static partial class EngineRegistrations
{
    /// <summary>The engines: models, their reads and writes, staged import and the workflow actions.</summary>
    public static IServiceCollection AddModelEngines(this IServiceCollection services)
    {
        AddModel(services);
        AddImports(services);
        AddPlatform(services);
        AddFlow(services);
        AddComponents(services);
        AddCutover(services);
        AddEditor(services);
        return services;
    }

    /// <summary>The engines' global search providers (after the module providers, as before).</summary>
    public static IServiceCollection AddModelEngineSearch(this IServiceCollection services)
    {
        AddModelSearch(services);
        return services;
    }

    /// <summary>The engines' background jobs (after the letter reminder job, as before).</summary>
    public static IServiceCollection AddModelEngineJobs(this IServiceCollection services, IConfiguration configuration)
    {
        AddModelJobs(services, configuration);
        AddFlowJobs(services, configuration);   // stream B's jobs, after stream A's
        return services;
    }

    static partial void AddModel(IServiceCollection services);
    static partial void AddPlatform(IServiceCollection services);
    static partial void AddFlow(IServiceCollection services);
    // The seams of streams D (imports, EngineRegistrations.Imports.cs), E (components, EngineRegistrations.Components.cs) and F (cut-over,
    // EngineRegistrations.Cutover.cs); each stream implements its own partial in its own file
    static partial void AddImports(IServiceCollection services);
    static partial void AddComponents(IServiceCollection services);
    static partial void AddCutover(IServiceCollection services);
    static partial void AddEditor(IServiceCollection services);
    static partial void AddModelSearch(IServiceCollection services);
    static partial void AddModelJobs(IServiceCollection services, IConfiguration configuration);
    static partial void AddFlowJobs(IServiceCollection services, IConfiguration configuration);
}
