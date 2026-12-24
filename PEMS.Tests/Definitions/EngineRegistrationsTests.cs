using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1286 (redesign C0): the engine registrations moved out of Program.cs into <see cref="EngineRegistrations"/>.
/// Nothing changes: each seam call adds the same services, with the same implementations and lifetimes, in the same order,
/// as the lines it replaced (copied below verbatim from Program.cs before the move), and Program.cs calls it where those lines were.
/// </summary>
public class EngineRegistrationsTests
{
    // ---- the lines as Program.cs had them before the move (origin/main 5750bf45, Program.cs:328-346, 788 and 931-932), verbatim ----

    private static void BeforeEngines(IServiceCollection services)
    {
        services.AddScoped<PEMS.Web.Definitions.RecordTypeRegistry>();
        services.AddSingleton<PEMS.Web.Definitions.RecordFormLoader>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAggregateProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordWorkflowProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ModelWorkflowProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RecordOptionsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.UserOptionsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordUpdateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordSaveAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateFromAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordDeleteAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordToggleAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportStageAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportCommitAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportDiscardAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowStartAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowTransitionAction>();
    }

    private static void BeforeSearch(IServiceCollection services)
    {
        services.AddScoped<ISearchableEntityProvider, PEMS.Web.Definitions.RecordSearchProvider>();
    }

    private static void BeforeJobs(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PEMS.Web.Definitions.RecordReminderOptions>(configuration.GetSection("RecordReminders"));
        services.AddHostedService<PEMS.Web.Definitions.RecordReminderBackgroundService>();
    }

    /// <summary>The seam calls, each as Program.cs makes it.</summary>
    private static readonly (string Call, string After, string? Before)[] Anchors =
    [
        ("PEMS.Web.Definitions.EngineRegistrations.AddModelEngines(builder.Services);",
            "builder.Services.AddSingleton<PEMS.Web.Definitions.EntityRecordLoader>();",
            "builder.Services.AddSingleton(PEMS.Web.Definitions.OperationCatalog.Scan("),
        ("PEMS.Web.Definitions.EngineRegistrations.AddModelEngineSearch(builder.Services);",
            "builder.Services.AddScoped<PEMS.Application.Interfaces.ICurrentUserContext, PEMS.Web.Security.CurrentUserContext>();",
            null),
        ("PEMS.Web.Definitions.EngineRegistrations.AddModelEngineJobs(builder.Services, builder.Configuration);",
            "});",   // the end of AddRateLimiter
            "builder.Services.AddScoped<PEMS.Application.Organization.IOrganizationSubordinateResolver"),
    ];

    private static IConfiguration Config(string runAt = "06:30") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RecordReminders:Enabled"] = "false",
            ["RecordReminders:RunAtLocalTime"] = runAt,
            ["RecordReminders:Culture"] = "en",
        }).Build();

    /// <summary>What a descriptor resolves to: service type, implementation (type, instance type or factory), lifetime and key.</summary>
    private static string Describe(ServiceDescriptor d)
    {
        var impl = d.IsKeyedService
            ? d.KeyedImplementationType?.FullName ?? (d.KeyedImplementationInstance is { } ki ? "instance:" + ki.GetType().FullName : "factory")
            : d.ImplementationType?.FullName ?? (d.ImplementationInstance is { } i ? "instance:" + i.GetType().FullName : "factory");
        return $"{d.Lifetime} {d.ServiceType.FullName} -> {impl}{(d.IsKeyedService ? " key=" + d.ServiceKey : "")}";
    }

    /// <summary>The descriptors a registration adds on top of the services the app already has at that point (options and logging are registered long before).</summary>
    private static List<string> Added(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddLogging();
        var before = services.Count;
        register(services);
        return services.Skip(before).Select(Describe).ToList();
    }

    /// <summary>The engine registrations added after the move, each by its slice (not lines of Program.cs).</summary>
    private static readonly string[] NewSinceTheMove =
    [
        "Scoped PEMS.Application.Definitions.IDefinitionKeyedCheck -> PEMS.Web.Definitions.ModelFlowKeyedCheck",              // SCRUM-1304 (E1-B2)
        "Scoped PEMS.Application.Definitions.IDefinitionPublished -> PEMS.Web.Definitions.ModelFlowResponsiblesOnPublish",    // SCRUM-1304 (E1-B2)
        "Singleton PEMS.Web.Definitions.IGridDataProvider -> PEMS.Web.Definitions.ModelViewProvider",                         // SCRUM-1294 (IB1b), met in the merge of stream A
        "Singleton PEMS.Web.Definitions.IActionHandler -> PEMS.Web.Definitions.WorkflowMoveAction",                            // SCRUM-1294 (IB1b), met in the merge of stream A
    ];

    [Fact]
    public void The_moved_registrations_resolve_the_same_types()
    {
        var config = Config();

        var engines = Added(BeforeEngines);
        Assert.Equal(19, engines.Count);
        // SCRUM-1303 (main session ruling): the seam may grow (stream partials add their engines), so the 19 moved descriptors must all be there, in the same relative order
        var seamEngines = Added(s => EngineRegistrations.AddModelEngines(s));
        var found = 0;
        foreach (var d in seamEngines)
            if (found < engines.Count && d == engines[found]) found++;
        Assert.True(found == engines.Count, $"AddModelEngines lacks, or reorders, the moved registration '{(found < engines.Count ? engines[found] : "")}'.");
        Assert.All(NewSinceTheMove, d => Assert.Contains(d, seamEngines));   // SCRUM-1304: the flow stream's own registrations are there

        var search = Added(BeforeSearch);
        Assert.Single(search);
        Assert.Contains(search[0], Added(s => EngineRegistrations.AddModelEngineSearch(s)));   // SCRUM-1087: the seam grew by the typed search and its rows

        var jobs = Added(s => BeforeJobs(s, config));
        Assert.Equal(3, jobs.Count);   // the change-token source and the configure step of the options, then the hosted service
        var seamJobs = Added(s => EngineRegistrations.AddModelEngineJobs(s, config));
        Assert.Equal(jobs, seamJobs.Take(jobs.Count).ToList());   // the moved lines first, unchanged and in their order
        Assert.Equal(6, seamJobs.Count - jobs.Count);   // SCRUM-1080: and the timed reminders; SCRUM-1304 (E1-B12): then the flow timers' options and hosted service; SCRUM-1250 (wave 3): and the record index queue with its hosted service
        Assert.Contains("Singleton Microsoft.Extensions.Hosting.IHostedService -> PEMS.Web.Definitions.ModelFlowTimerBackgroundService", seamJobs);
        Assert.Contains("Singleton Microsoft.Extensions.Hosting.IHostedService -> PEMS.Web.Definitions.RecordIndexBackgroundService", seamJobs);
        Assert.Contains("Singleton Microsoft.Extensions.Hosting.IHostedService -> PEMS.Web.Definitions.RecordTimedReminderBackgroundService", seamJobs);

        // the options still bind the RecordReminders section
        var seam = new ServiceCollection();
        seam.AddOptions();
        EngineRegistrations.AddModelEngineJobs(seam, config);
        using var sp = seam.BuildServiceProvider();
        var options = sp.GetRequiredService<IOptions<RecordReminderOptions>>().Value;
        Assert.False(options.Enabled);
        Assert.Equal("06:30", options.RunAtLocalTime);
        Assert.Equal("en", options.Culture);
    }

    [Fact]
    public void Program_calls_the_seam_where_the_moved_lines_were_and_registers_none_of_them_itself()
    {
        var program = File.ReadAllText(RepoFile("PEMS.Web", "Program.cs"));
        var code = program.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)).ToList();

        foreach (var (call, after, before) in Anchors)
        {
            var at = code.FindIndex(l => l.StartsWith(call, StringComparison.Ordinal));
            Assert.True(at > 0, $"Program.cs does not call {call}");
            Assert.Single(code, l => l.StartsWith(call, StringComparison.Ordinal));
            Assert.StartsWith(after, code[at - 1], StringComparison.Ordinal);
            if (before is not null) Assert.StartsWith(before, code[at + 1], StringComparison.Ordinal);
        }

        // the moved registrations are made by the seam only (once), not again by Program.cs
        var moved = new ServiceCollection();
        BeforeEngines(moved);
        BeforeSearch(moved);
        BeforeJobs(moved, Config());
        foreach (var type in moved.Select(d => d.ImplementationType).OfType<Type>().Where(t => t.Namespace == "PEMS.Web.Definitions").Distinct())
            Assert.DoesNotContain("PEMS.Web.Definitions." + type.Name + ">", program, StringComparison.Ordinal);
        Assert.DoesNotContain("RecordReminderOptions", program, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_grid_provider_and_action_key_is_registered_once()
    {
        // the app's providers and handlers: the seam's, and the ones Program.cs still registers itself
        var services = new ServiceCollection();
        EngineRegistrations.AddModelEngines(services);
        var program = File.ReadAllText(RepoFile("PEMS.Web", "Program.cs"));
        var web = typeof(EngineRegistrations).Assembly;
        foreach (var contract in new[] { typeof(IGridDataProvider), typeof(IActionHandler), typeof(IDataSourceProvider) })
        {
            var pattern = $@"<PEMS\.Web\.Definitions\.{contract.Name}(?:, |>\(sp => new )PEMS\.Web\.Definitions\.(\w+)[>(]";
            foreach (Match m in Regex.Matches(program, pattern))
                services.AddSingleton(contract, web.GetType("PEMS.Web.Definitions." + m.Groups[1].Value, throwOnError: true)!);
        }

        foreach (var contract in new[] { typeof(IGridDataProvider), typeof(IActionHandler), typeof(IDataSourceProvider) })
        {
            var types = services.Where(d => d.ServiceType == contract).Select(d => d.ImplementationType!).ToList();
            Assert.NotEmpty(types);
            Assert.Equal(types.Count, types.Distinct().Count());   // no implementation twice
            var keys = types.SelectMany(t => KeysOf(t).Select(k => (Type: t.Name, Key: k))).ToList();
            Assert.All(keys, k => Assert.False(string.IsNullOrEmpty(k.Key), $"{k.Type} has no key"));
            var twice = keys.GroupBy(k => k.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(k => k.Type))}").ToList();
            Assert.True(twice.Count == 0, $"{contract.Name} keys registered more than once: {string.Join("; ", twice)}");
        }
        // the seam's own keys are among them
        Assert.Contains("record.create", services.Where(d => d.ServiceType == typeof(IActionHandler)).SelectMany(d => KeysOf(d.ImplementationType!)));
        Assert.Contains("model-workflow", services.Where(d => d.ServiceType == typeof(IGridDataProvider)).SelectMany(d => KeysOf(d.ImplementationType!)));
    }

    /// <summary>The keys a registered type answers to: its own key, or, for a handler given its key by the constructor
    /// (registered once per key in a loop, as the change-set actions), each key constant it declares.</summary>
    private static IEnumerable<string?> KeysOf(Type type)
    {
        var key = KeyOf(type);
        if (key is not null || !type.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(string) && p.Name == "key"))) return [key];
        return type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string?)f.GetRawConstantValue());
    }

    /// <summary>The key of a provider or handler, read from an instance made with empty dependencies (the keys are constants or constructor constants).</summary>
    private static string? KeyOf(Type type)
    {
        object instance;
        var ctor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault();
        try
        {
            instance = ctor is null
                ? RuntimeHelpers.GetUninitializedObject(type)
                : ctor.Invoke(ctor.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
        }
        catch (TargetInvocationException)
        {
            instance = RuntimeHelpers.GetUninitializedObject(type);
        }
        return (string?)type.GetProperty("Key")!.GetValue(instance);
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine([dir!.FullName, .. parts]);
    }
}
