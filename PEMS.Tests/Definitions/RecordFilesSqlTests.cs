using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1296 (E2 IB4a), heavy: the GET route <c>GET /a/{key}</c> over a real table and the record engine's row access. A synthetic model <c>desk.ticket</c> whose rows a
/// <c>Staff</c> user sees only when he owns them; its file field holds keys of the folder <c>m/desk/ticket</c>. Runs on a throwaway database (after R17, with the other SQL classes).
/// </summary>
public sealed class RecordFilesSqlTests
{
    private const string TypeJson = """
    { "titleField": "title",
      "fields": [ { "slug": "title", "type": "text", "maxLength": 100 }, { "slug": "evidence", "type": "file" }, { "slug": "owner", "type": "user" } ],
      "rowAccess": [ { "roles": ["Staff"], "where": { "owner": "$user" } } ] }
    """;
    private const string GridJson = """{ "kind": "grid", "provider": "record", "parameters": { "model": "desk.ticket", "fields": ["title", "evidence", "owner"] } }""";

    private sealed class Store(params (string Kind, string Key, string Payload)[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        {
            var hit = items.FirstOrDefault(i => i.Kind == kind && i.Key == key);
            return Task.FromResult(hit.Key is null ? null : new PublishedDefinition(kind, key, appKey, 1, hit.Payload, "h"));
        }
    }

    private sealed class Allow(bool may = true) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(may);
    }

    private sealed class Files : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream("%PDF-1.4"u8.ToArray()));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(key.StartsWith("m/desk/ticket/", StringComparison.Ordinal) || key == "desk/old.pdf");
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_get_route_previews_a_pdf_of_a_readable_row_and_refuses_an_unreadable_one()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        const string mine = "m/desk/ticket/mine.pdf", theirs = "m/desk/ticket/theirs.pdf";
        await using (var db = sql.NewContext())
        {
            await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("desk"));
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.Parse("desk", "ticket", JsonNode.Parse(TypeJson)!.AsObject())));
            await db.Database.ExecuteSqlRawAsync($"INSERT INTO {RecordSql.Quoted("desk.ticket")} ([title], [evidence], [owner]) VALUES (N'Mine', {{0}}, N'hamid'), (N'Theirs', {{1}}, N'sara')", mine, theirs);
        }

        var store = new Store(("model", "desk.ticket", TypeJson), ("data-source", "desk.ticket", GridJson), ("action", "desk.ticket.file", RecordFilesTests.DownloadAction("desk", "ticket", "evidence").ToJsonString()));
        var access = new Allow();
        var services = new ServiceCollection();
        services.AddScoped<PEMSDbContext>(_ => sql.NewContext());
        services.AddSingleton<IDefinitionStore>(store);
        services.AddSingleton<IDefinitionAccess>(access);
        services.AddScoped<RecordModelRegistry>();
        services.AddSingleton<IFileStorageService>(new Files());
        services.AddScoped(sp => new DataSourceExecutor(store, access, [new RecordGridProvider(sp.GetRequiredService<IServiceScopeFactory>())]));
        var scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var actions = new ActionExecutor(store, access, [new FileDownloadAction(scopes)]);

        ActionHostController Route(string key)
        {
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Staff")], "test")) };
            http.Request.Method = "GET";
            http.Request.QueryString = new QueryString("?key=" + Uri.EscapeDataString(key));
            return new ActionHostController(actions, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = http } };
        }

        var own = Route(mine);
        var shown = Assert.IsType<FileStreamResult>(await own.Show("desk.ticket.file", default));
        Assert.Equal("application/pdf", shown.ContentType);
        Assert.StartsWith("inline", own.Response.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
        Assert.Equal(SafeFileHeadersPdfPolicy, own.Response.Headers.ContentSecurityPolicy.ToString());

        Assert.IsType<NotFoundResult>(await Route(theirs).Show("desk.ticket.file", default));     // a row the user may not read: the same answer as no file
    }

    /// <summary>SCRUM-1469: the action <c>m.x.file</c> the engine gives the model itself.</summary>
    [Fact]
    public async Task The_file_of_a_record_opens_for_who_reads_the_record_and_for_nobody_else()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using (var db = sql.NewContext())
        {
            await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("desk"));
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.Parse("desk", "ticket", JsonNode.Parse(TypeJson)!.AsObject())));
            foreach (var (title, key, owner) in new[] { ("Mine", "m/desk/ticket/mine.pdf", "hamid"), ("Theirs", "m/desk/ticket/theirs.pdf", "sara"), ("Old", "desk/old.pdf", "hamid"), ("Empty", "", "hamid") })
                await db.Database.ExecuteSqlRawAsync($"INSERT INTO {RecordSql.Quoted("desk.ticket")} ([title], [evidence], [owner]) VALUES ({{0}}, NULLIF({{1}}, N''), {{2}})", title, key, owner);
        }

        async Task<IActionResult> Show(string query, bool may = true)
        {
            var store = new DerivedModelStore(new Store(("model", "desk.ticket", TypeJson)));
            var access = new Allow(may);
            var services = new ServiceCollection();
            services.AddScoped<PEMSDbContext>(_ => sql.NewContext());
            services.AddSingleton<IDefinitionStore>(store);
            services.AddSingleton<IDefinitionAccess>(access);
            services.AddScoped<RecordModelRegistry>();
            services.AddSingleton<IFileStorageService>(new Files());
            var actions = new ActionExecutor(store, access, [new FileDownloadAction(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>())]);
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Staff")], "test")) };
            http.Request.Method = "GET";
            http.Request.QueryString = new QueryString(query);
            return await new ActionHostController(actions, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = http } }.Show("desk.ticket.file", default);
        }

        Assert.IsType<FileStreamResult>(await Show("?id=1&field=evidence"));
        Assert.IsType<FileStreamResult>(await Show("?id=1&key=m/desk/ticket/mine.pdf"));
        Assert.IsType<FileStreamResult>(await Show("?id=3"));                                 // stored by a form in another folder
        Assert.IsType<ForbidResult>(await Show("?id=1", may: false));                         // without the read right
        Assert.IsType<NotFoundResult>(await Show("?id=2"));                                   // a row of someone else
        Assert.IsType<NotFoundResult>(await Show("?id=1&key=m/desk/ticket/theirs.pdf"));      // the key of another row
        Assert.IsType<NotFoundResult>(await Show("?key=m/desk/ticket/mine.pdf"));             // no record named
        Assert.IsType<NotFoundResult>(await Show("?id=4"));                                   // no file
    }

    private static string SafeFileHeadersPdfPolicy => PEMS.Web.Security.Uploads.SafeFileHeaders.PdfPolicy;
}
