using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Search;

/// <summary>Every search a shipped model declares runs on SQL Server: for the palette and for a form field that picks a record. A refused query is told in the log and finds nothing, so only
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

    [Fact]
    public async Task Every_shipped_search_is_a_query_the_server_takes()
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

        var log = new Kept();
        var search = new RecordSearchProvider(scope.ServiceProvider, new FakeCurrentUserService { UserId = 1, Roles = ["SystemAdmin"] }, log: log);
        var typed = models.Where(m => m is { Adopt: not null, Search.Typed: not null }).Select(m => m.Search!.Typed!.Type).ToList();
        Assert.Contains("Equipment", typed);
        foreach (var type in typed)
            foreach (var pick in new[] { false, true })
                await search.SearchTypeAsync(type, "abc-12", 1, 20, null, pick, CancellationToken.None);
        Assert.True(log.Lines.Count == 0, string.Join("\n", log.Lines.Distinct()));
    }
}
