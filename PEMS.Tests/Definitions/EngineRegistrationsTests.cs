using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The services the engines register (<see cref="EngineRegistrations"/>).</summary>
public class EngineRegistrationsTests
{
    [Fact]
    public void The_reminder_options_bind_their_section()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RecordReminders:Enabled"] = "false", ["RecordReminders:RunAtLocalTime"] = "06:30", ["RecordReminders:Culture"] = "en",
        }).Build();
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddModelEngineJobs(config);
        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<IOptions<RecordReminderOptions>>().Value;
        Assert.Equal((false, "06:30", "en"), (options.Enabled, options.RunAtLocalTime, options.Culture));
    }

    [Fact]
    public void Every_part_a_definition_names_is_registered_once_by_its_key()
    {
        var services = new ServiceCollection();
        services.AddModelEngines();
        List<string> Keys(Type contract)
        {
            var parts = services.Where(d => d.ServiceType == contract).ToList();
            Assert.All(parts, d => Assert.Equal(ServiceLifetime.Singleton, d.Lifetime));
            var keys = parts.Select(d => (Type: d.ImplementationType!.Name, Key: KeyOf(d.ImplementationType!))).ToList();
            Assert.All(keys, k => Assert.False(string.IsNullOrEmpty(k.Key), $"{k.Type} has no key"));
            var twice = keys.GroupBy(k => k.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(k => k.Type))}");
            Assert.Empty(twice);
            return keys.Select(k => k.Key!).ToList();
        }

        Assert.Superset(ShippedKinds.ActionHandlers().Select(h => h.Key).ToHashSet(), Keys(typeof(IActionHandler)).ToHashSet());
        Assert.Superset(ShippedKinds.GridProviders().Select(p => p.Key).ToHashSet(), Keys(typeof(IGridDataProvider)).ToHashSet());
        Assert.Superset(ShippedKinds.OptionsProviders().Select(p => p.Key).ToHashSet(), Keys(typeof(IDataSourceProvider)).ToHashSet());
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
}
