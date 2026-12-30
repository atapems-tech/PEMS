using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Search;

/// <summary>The shipped models against the tables of SQL Server. Every search a shipped model declares runs on SQL Server: for the palette and for a form field that picks a record. A refused query is told in the log and finds nothing, so only
/// the log shows it.</summary>
public sealed class ShippedSearchSqlTests
{
    private sealed class Kept : ILogger<RecordSearchProvider>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add($"{formatter(state, exception)} {exception?.Message}");
    }

    // the shipped models over the tables of the server
    private static async Task WithModelsAsync(Func<IServiceProvider, PEMSDbContext, IReadOnlyCollection<RecordModel>, Task> check)
    {
        await using var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton<IDefinitionStore>(ShippedFiles.Store)
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddScoped<RecordModelRegistry>()
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var models = await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().ModelsAsync(CancellationToken.None);
        foreach (var model in models.Where(m => m.Adopt is not null))
        {
            ModelAdoptions.Register(model, db.Model);
            if (ModelAdoptions.TableOf(model.Key) is not { Parts: not null } split) continue;
            await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema(model.Key.Split('.')[0]));   // the view over two tables, as every start makes it
            await db.Database.ExecuteSqlRawAsync(ModelAdoptions.ViewSql(split));
        }
        await check(scope.ServiceProvider, db, models);
    }

    /// <summary>SCRUM-1541: a yes/no field nobody answered wrote NULL in a column that takes none, so the whole action failed. The tests in memory have no such rule.</summary>
    [Fact]
    public Task A_yes_no_field_of_a_column_that_must_be_filled_has_a_value_of_its_own() => WithModelsAsync(async (_, db, models) =>
    {
        var mustFill = (await db.Database.SqlQueryRaw<string>("""
            SELECT QUOTENAME(OBJECT_SCHEMA_NAME(c.object_id)) + '.' + QUOTENAME(OBJECT_NAME(c.object_id)) + '.' + QUOTENAME(c.name) AS [Value]
            FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
            WHERE t.name = 'bit' AND c.is_nullable = 0 AND c.default_object_id = 0
            """).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("[dbo].[WorkOrderChangeLogs].[IsSecurityEvent]", mustFill);
        var open = models.Where(m => m.Adopt is { Write: true }).SelectMany(m => m.Fields
            .Where(f => f is { Type: "bool", Default: null, Required: false, Compute: null } && ModelAdoptions.TableOf(m.Key) is { } table
                && mustFill.Contains(table.Table + "." + RecordSql.Column(m, f.Name))).Select(f => m.Key + "." + f.Name));
        Assert.Empty(open);
    });

    /// <summary>SCRUM-1541: a count of a rule compared a column with the word "lookups.space.owner-department", so no task with an assignee could be made.</summary>
    [Fact]
    public Task Every_save_rule_asks_what_the_server_can_answer() => WithModelsAsync(async (services, db, models) =>
    {
        static object? Sample(RecordField f) => f.Type switch
        {
            "lookup" => 1, "number" => 1d, "bool" => true, "date" or "datetime" => new DateTime(2026, 12, 30), "text" => "x", _ => null,
        };
        var refused = new List<string>();
        foreach (var model in models.Where(m => m.Adopt is not null))
            try
            {
                await RecordRules.CheckAsync(services, db, model, model.Fields.ToDictionary(f => f.Name, Sample, StringComparer.Ordinal), null, "tester", default);
            }
            catch (Microsoft.Data.SqlClient.SqlException e) { if (e.Number != 208) refused.Add($"{model.Key}: {e.Message}"); }
        Assert.Empty(refused);   // 208: a table only a start makes is not in this database
    });

    /// <summary>SCRUM-1541: the id was asked twice and then sorted by its name, which the server refuses: such a list was an error page.</summary>
    [Fact]
    public Task The_choices_of_every_tree_are_read_with_their_path_and_searched() => WithModelsAsync(async (services, _, models) =>
    {
        var trees = models.Where(m => m.Adopt is not null && RecordLookupPaths.ParentOf(m) is not null).ToList();
        Assert.Contains(trees, m => m.Key == "assets.functional-location");
        var options = new RecordOptionsProvider(services.GetRequiredService<IServiceScopeFactory>());
        foreach (var tree in trees)
            foreach (var search in new[] { null, new OptionSearch("abc", 1) })
                await options.LoadAsync(new("en", ["SystemAdmin"], "tester", new Dictionary<string, string?>
                    { ["model"] = tree.Key, ["value"] = "id", ["label"] = tree.Fields.First(f => f.Type == "text").Name, ["path"] = "true" }, Search: search), CancellationToken.None);
    });

    [Fact]
    public Task Every_shipped_search_is_a_query_the_server_takes() => WithModelsAsync(async (services, _, models) =>
    {
        var log = new Kept();
        var search = new RecordSearchProvider(services, new FakeCurrentUserService { UserId = 1, Roles = ["SystemAdmin"] }, log: log);
        var typed = models.Where(m => m is { Adopt: not null, Search.Typed: not null }).Select(m => m.Search!.Typed!.Type).ToList();
        Assert.Contains("Equipment", typed);
        foreach (var type in typed)
            foreach (var pick in new[] { false, true })
                await search.SearchTypeAsync(type, "abc-12", 1, 20, null, pick, CancellationToken.None);
        Assert.True(log.Lines.Count == 0, string.Join("\n", log.Lines.Distinct()));
    });
}
