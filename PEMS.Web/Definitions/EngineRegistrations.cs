namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1286 (redesign C0): the registration seam of the model engines, so that no engine slice edits Program.cs.
/// Each stream adds its services in its own file: <c>EngineRegistrations.Model.cs</c> (stream A, model and write pipeline),
/// <c>EngineRegistrations.Flow.cs</c> (stream B, flow) and <c>EngineRegistrations.Platform.cs</c> (stream C, platform); SCRUM-1303 (G7): <c>EngineRegistrations.Imports.cs</c>
/// (stream D, staged import), <c>.Components.cs</c> (stream E) and <c>.Cutover.cs</c> (stream F).
/// Program.cs calls the three phases where the lines they replace stood, so every service keeps its place among the
/// others of its type (the order of IEnumerable&lt;T&gt;: the global search lists its providers in it, and the host starts
/// its hosted services in it). A new registration goes into its stream's method of the phase it belongs to.
/// </summary>
public static partial class EngineRegistrations
{
    /// <summary>The engines: record types, their reads and writes, staged import and the workflow actions.</summary>
    public static IServiceCollection AddModelEngines(this IServiceCollection services)
    {
        AddModel(services);
        AddImports(services);
        AddPlatform(services);
        AddFlow(services);
        AddComponents(services);
        AddCutover(services);
        AddFunctions(services);   // SCRUM-1318 (W0-1): every named function of the home PEMS.Web/Functions/<Module>/ (EngineRegistrations.Functions.cs)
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
        AddFlowJobs(services, configuration);   // SCRUM-1304 (E1-B12): stream B's jobs, after stream A's
        return services;
    }

    static partial void AddModel(IServiceCollection services);
    static partial void AddPlatform(IServiceCollection services);
    static partial void AddFlow(IServiceCollection services);
    // SCRUM-1303 (C0, G7 amendment of the E2 specs): the seams of streams D (imports, EngineRegistrations.Imports.cs), E (components, EngineRegistrations.Components.cs)
    // and F (cut-over, EngineRegistrations.Cutover.cs); each stream implements its own partial in its own file
    static partial void AddImports(IServiceCollection services);
    static partial void AddComponents(IServiceCollection services);
    static partial void AddCutover(IServiceCollection services);
    // SCRUM-1318 (W0-1): the home of the module functions; one generic scan, so no module adds a line here or in Program.cs
    static partial void AddFunctions(IServiceCollection services);
    static partial void AddModelSearch(IServiceCollection services);
    static partial void AddModelJobs(IServiceCollection services, IConfiguration configuration);
    static partial void AddFlowJobs(IServiceCollection services, IConfiguration configuration);
}
