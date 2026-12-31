using System.Reflection;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1296 (E2 IB4a, spec IB4 and ruling 1): the pure parts of a model file field (<see cref="RecordFiles"/>), the inline mode of <c>file.download</c>, and the GET route
/// <c>GET /a/{key}</c> (<see cref="ActionHostController"/>) that shows a stored file inline under the rule of <c>/Files/Preview</c>. Synthetic model <c>desk.ticket</c>; fakes only, no database.
/// </summary>
public sealed class RecordFilesTests
{
    private const string Folder = "m/desk/ticket";

    private sealed class Files(params string[] keys) : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([7, 8, 9]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(keys.Contains(key, StringComparer.Ordinal));
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    /// <summary>The model grid as the owning-row check reads it: <paramref name="rows"/> rows are readable, whatever the filter.</summary>
    private sealed class Rows(int rows) : IGridDataProvider
    {
        public string Key => "desk-rows";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
            => Task.FromResult(((IReadOnlyList<object>)Enumerable.Range(1, rows).Select(i => (object)new { id = i }).ToList(), rows));
    }

    private sealed class Store(params (string Kind, string Key, string Payload)[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        {
            var hit = items.FirstOrDefault(i => i.Kind == kind && i.Key == key);
            return Task.FromResult(hit.Key is null ? null : new PublishedDefinition(kind, key, appKey, 1, hit.Payload, "h"));
        }
    }

    private sealed class Access(bool allow = true) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow);
    }

    /// <summary>A writing handler: it must never run from a GET.</summary>
    private sealed class Delete : IActionHandler
    {
        public int Runs;
        public string Key => "record.delete";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) { Runs++; return Task.FromResult(ActionOutcome.Done()); }
    }

    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;

    /// <summary>The download action <c>m.x.file</c> of a file field, as a module writes it.</summary>
    internal static JsonObject DownloadAction(string module, string model, string fieldSlug) => new()
    {
        ["kind"] = "handler",
        ["handler"] = FileDownloadAction.HandlerKey,
        ["permission"] = ModelRecords.Permission(module, model, "read"),
        ["parameters"] = new JsonObject
        {
            ["prefix"] = RecordFiles.Folder(module, model),
            ["authorizeBy"] = new JsonObject { ["dataSource"] = Slug.Address(module, model), ["filter"] = fieldSlug },
            ["inline"] = true,
        },
    };

    private static readonly string FileAction = DownloadAction("desk", "ticket", "evidence").ToJsonString();
    private const string PlainDownload = """{ "kind": "handler", "handler": "file.download", "parameters": { "prefix": "m/desk/ticket" } }""";
    private const string DeleteAction = """{ "kind": "handler", "handler": "record.delete", "parameters": { "model": "desk.ticket" } }""";
    private const string Grid = """{ "kind": "grid", "provider": "desk-rows" }""";

    private static (ActionExecutor Actions, IServiceScopeFactory Scopes, Delete Delete) Engine(int readableRows = 1, bool allow = true, params string[] stored)
    {
        var store = new Store(("action", "desk.ticket.file", FileAction), ("action", "desk.ticket.plain", PlainDownload), ("action", "desk.ticket.delete", DeleteAction), ("data-source", "desk.ticket", Grid));
        var access = new Access(allow);
        var services = new ServiceCollection();
        services.AddSingleton<IFileStorageService>(new Files(stored));
        services.AddScoped(_ => new DataSourceExecutor(store, access, [new Rows(readableRows)]));
        var scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var delete = new Delete();
        return (new ActionExecutor(store, access, [new FileDownloadAction(scopes), delete]), scopes, delete);
    }

    private static DefaultHttpContext Http(string query)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Staff")], "test")) };
        http.Request.Method = "GET";
        http.Request.QueryString = new QueryString(query);
        return http;
    }

    private static ActionHostController Route(ActionExecutor actions, string query)
        => new(actions, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = Http(query) } };

    // ---- 4. the settings of a file field

    [Theory]
    [InlineData("""{ "slug": "evidence", "type": "file", "profile": "attachment", "maxFileMb": 20 }""", null)]
    [InlineData("""{ "slug": "evidence", "type": "file" }""", null)]
    [InlineData("""{ "slug": "evidence", "type": "file", "profile": "pdf", "maxFileMb": 500 }""", null)]
    [InlineData("""{ "slug": "evidence", "type": "file", "profile": "exe" }""", "/fields/3/profile")]
    [InlineData("""{ "slug": "evidence", "type": "file", "profile": 1 }""", "/fields/3/profile")]
    [InlineData("""{ "slug": "evidence", "type": "file", "maxFileMb": 0 }""", "/fields/3/maxFileMb")]
    [InlineData("""{ "slug": "evidence", "type": "file", "maxFileMb": 501 }""", "/fields/3/maxFileMb")]
    [InlineData("""{ "slug": "evidence", "type": "file", "maxFileMb": 2.5 }""", "/fields/3/maxFileMb")]
    [InlineData("""{ "slug": "evidence", "type": "file", "maxFileMb": "20" }""", "/fields/3/maxFileMb")]
    [InlineData("""{ "slug": "title", "type": "text", "profile": "attachment" }""", "/fields/3/profile")]
    [InlineData("""{ "slug": "title", "type": "text", "maxFileMb": 20 }""", "/fields/3/maxFileMb")]
    public void A_bad_profile_or_limit_is_refused_at_its_pointer(string field, string? pointer)
    {
        var errors = RecordFiles.Check(P(field), "/fields/3");
        if (pointer is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void The_derived_upload_and_download_settings_pass_their_handlers_checks()
    {
        Assert.Equal(Folder, RecordFiles.Folder("desk", "ticket"));
        Assert.Equal("desk.ticket.file", RecordFiles.ActionKey("desk", "ticket"));

        var upload = RecordFiles.UploadParameters("desk", "ticket", P("""{ "slug": "evidence", "type": "file", "profile": "pdf", "maxFileMb": 20, "required": true }"""));
        Assert.Empty(new FileUploadAction(null!, null!).ValidateParameters(upload));
        Assert.Equal("evidence", (string?)upload["field"]);
        Assert.Equal("pdf", (string?)upload["profile"]);
        Assert.Equal(Folder, (string?)upload["folder"]);
        Assert.Equal(20, (int?)upload["maxFileMb"]);
        Assert.Equal(true, (bool?)upload["required"]);

        var plain = RecordFiles.UploadParameters("desk", "ticket", P("""{ "slug": "evidence", "type": "file" }"""));   // no profile: an attachment; no limit: the setting's
        Assert.Equal("attachment", (string?)plain["profile"]);
        Assert.Null(plain["maxFileMb"]);
        Assert.Empty(new FileUploadAction(null!, null!).ValidateParameters(plain));

        var download = DownloadAction("desk", "ticket", "evidence");
        Assert.Equal("file.download", (string?)download["handler"]);
        Assert.Equal("desk.ticket.read", (string?)download["permission"]);
        Assert.Empty(new FileDownloadAction(null!).ValidateParameters((JsonObject)download["parameters"]!));
    }

    // ---- 5. only the model folder, only a readable row

    [Fact]
    public async Task The_download_serves_only_keys_of_the_model_folder_of_a_readable_row()
    {
        var parameters = (JsonObject)DownloadAction("desk", "ticket", "evidence")["parameters"]!;
        Assert.Equal(Folder, (string?)parameters["prefix"]);
        Assert.Equal("desk.ticket", (string?)parameters["authorizeBy"]!["dataSource"]);
        Assert.Equal("evidence", (string?)parameters["authorizeBy"]!["filter"]);

        async Task<ActionOutcome> Run(string key, int rows)
        {
            var (_, scopes, _) = Engine(rows, true, key);
            var values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["key"] = key };
            return await new FileDownloadAction(scopes).ExecuteAsync(new ActionInvocation(values, "en", ["Staff"], "hamid", parameters), default);
        }

        var served = await Run(Folder + "/a1.pdf", 1);
        Assert.True(served.Ok);
        Assert.Equal([7, 8, 9], served.File!.Bytes);
        Assert.False((await Run(Folder + "/a1.pdf", 0)).Ok);                     // no readable row owns the key
        Assert.False((await Run("m/desk/other/a1.pdf", 1)).Ok);                  // another model's folder
        Assert.False((await Run("m/desk/ticket-old/a1.pdf", 1)).Ok);             // a folder that only starts like it
        Assert.False((await Run(Folder + "/../other/a1.pdf", 1)).Ok);            // no way out of the folder
    }

    // ---- 5b. the action the engine gives a model with a file field (SCRUM-1469)

    [Theory]
    [InlineData("""{ "titleField": "title", "fields": [ { "slug": "title", "type": "text" }, { "slug": "evidence", "type": "file" } ] }""", true)]
    [InlineData("""{ "titleField": "title", "fields": [ { "slug": "title", "type": "text" }, { "slug": "evidence", "type": "file" } ], "derived": "read" }""", true)]
    [InlineData("""{ "titleField": "title", "fields": [ { "slug": "title", "type": "text" }, { "slug": "evidence", "type": "file" } ], "derived": "none" }""", false)]
    [InlineData("""{ "titleField": "title", "fields": [ { "slug": "title", "type": "text" } ] }""", false)]
    public async Task A_model_with_a_file_field_gets_the_action_that_opens_it_unless_it_gives_no_reads(string model, bool given)
    {
        var action = await new DerivedModelStore(new Store(("model", "desk.ticket", model))).GetPublishedAsync("action", RecordFiles.ActionKey("desk", "ticket"));

        Assert.Equal(given, action is not null);
        if (action is null) return;
        var payload = P(action.PayloadJson);
        Assert.True(ActionHostController.Servable(payload));
        Assert.Equal("desk.ticket.read", (string?)payload["permission"]);
        Assert.Empty(new FileDownloadAction(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Theory]
    [InlineData(null, null, "Staff", "m/desk/ticket/a1.pdf")]                         // the first field with a file
    [InlineData("letter", null, "Staff", "desk/b2.pdf")]                              // the named one, wherever its form stored it
    [InlineData(null, "desk/b2.pdf", "Staff", "desk/b2.pdf")]
    [InlineData(null, "m/desk/ticket/other.pdf", "Staff", null)]                      // a key the row does not hold
    [InlineData("letter", "m/desk/ticket/a1.pdf", "Staff", null)]
    [InlineData("title", null, "Staff", null)]                                        // no file field
    [InlineData("secret", null, "Staff", null)]                                       // a field of another role
    [InlineData("secret", null, "Boss", "m/desk/ticket/c3.pdf")]
    [InlineData("foreign", null, "Staff", null)]                                      // the folder of another model
    [InlineData("outside", null, "Staff", null)]
    public void Only_a_key_the_row_holds_in_a_field_of_the_reader_is_opened(string? field, string? key, string role, string? opened)
    {
        var type = ModelRecords.Parse("desk", "ticket", P("""
            { "titleField": "title", "fields": [ { "slug": "title", "type": "text" }, { "slug": "empty", "type": "file" }, { "slug": "evidence", "type": "file" }, { "slug": "letter", "type": "file" },
              { "slug": "secret", "type": "file", "read": [ "Boss" ] }, { "slug": "foreign", "type": "file" }, { "slug": "outside", "type": "file" } ] }
            """));
        var row = new Dictionary<string, object?> { ["title"] = "m/desk/ticket/title.pdf", ["empty"] = null, ["evidence"] = Folder + "/a1.pdf", ["letter"] = "desk/b2.pdf",
            ["secret"] = Folder + "/c3.pdf", ["foreign"] = "m/desk/other/d4.pdf", ["outside"] = "desk/../secrets.txt" };

        Assert.Equal(opened, RecordFiles.HeldKey(type, row, [role], field, key));
    }

    // ---- 6. inline for pdf, images and text; a download for the rest

    [Theory]
    [InlineData("a1.pdf", "inline", "application/pdf")]
    [InlineData("a1.png", "inline", "image/png")]
    [InlineData("a1.jpg", "inline", "image/jpeg")]
    [InlineData("a1.txt", "inline", "text/plain")]
    [InlineData("a1.docx", "attachment", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("a1.csv", "attachment", "text/csv")]
    [InlineData("a1.html", "attachment", "application/octet-stream")]
    public async Task Inline_serves_pdf_images_and_text_and_downloads_the_rest(string name, string disposition, string type)
    {
        var key = Folder + "/" + name;
        var route = Route(Engine(1, true, key).Actions, "?key=" + Uri.EscapeDataString(key) + "&id=4");
        var result = Assert.IsType<FileStreamResult>(await route.Show("desk.ticket.file", default));
        using var content = new MemoryStream();
        await result.FileStream.CopyToAsync(content);
        Assert.Equal([7, 8, 9], content.ToArray());
        Assert.Equal(type, result.ContentType);
        Assert.True(string.IsNullOrEmpty(result.FileDownloadName));                 // the disposition is SafeFileHeaders', never MVC's attachment
        var headers = route.Response.Headers;
        Assert.StartsWith(disposition, headers.ContentDisposition.ToString(), StringComparison.Ordinal);
        Assert.Contains(name, headers.ContentDisposition.ToString(), StringComparison.Ordinal);
        Assert.Equal("nosniff", headers.XContentTypeOptions.ToString());
        Assert.False(string.IsNullOrEmpty(headers.ContentSecurityPolicy.ToString()));
    }

    [Fact]
    public async Task The_address_cannot_rename_the_file_to_change_how_it_is_served()
    {
        var key = Folder + "/a1.html";
        var route = Route(Engine(1, true, key).Actions, "?key=" + Uri.EscapeDataString(key) + "&fileName=a1.pdf");
        var result = Assert.IsType<FileStreamResult>(await route.Show("desk.ticket.file", default));
        Assert.Equal("application/octet-stream", result.ContentType);
        Assert.StartsWith("attachment", route.Response.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
    }

    // ---- 7. a GET runs only an inline file.download

    [Fact]
    public async Task The_get_route_refuses_an_action_that_is_not_an_inline_file_download()
    {
        var key = Folder + "/a1.pdf";
        var (actions, _, delete) = Engine(1, true, key);
        var query = "?key=" + Uri.EscapeDataString(key) + "&id=4";
        Assert.IsType<NotFoundResult>(await Route(actions, query).Show("desk.ticket.delete", default));     // a writing action
        Assert.Equal(0, delete.Runs);
        Assert.IsType<NotFoundResult>(await Route(actions, query).Show("desk.ticket.plain", default));      // a file.download without inline
        Assert.IsType<NotFoundResult>(await Route(actions, query).Show("desk.ticket.none", default));       // no such action
        Assert.IsType<NotFoundResult>(await Route(actions, query).Show("Desk/../x", default));              // not a key
        Assert.IsType<FileStreamResult>(await Route(actions, query).Show("desk.ticket.file", default));
    }

    [Fact]
    public async Task The_get_route_runs_the_action_with_the_users_rights()
    {
        var key = Folder + "/a1.pdf";
        var query = "?key=" + Uri.EscapeDataString(key);
        Assert.IsType<ForbidResult>(await Route(Engine(1, false, key).Actions, query).Show("desk.ticket.file", default));     // the action's permission
        Assert.IsType<NotFoundResult>(await Route(Engine(0, true, key).Actions, query).Show("desk.ticket.file", default));    // no readable row: nothing is revealed
        Assert.IsType<NotFoundResult>(await Route(Engine(1, true).Actions, query).Show("desk.ticket.file", default));         // not stored
        Assert.IsType<NotFoundResult>(await Route(Engine(1, true, "m/desk/other/a1.pdf").Actions, "?key=m%2Fdesk%2Fother%2Fa1.pdf").Show("desk.ticket.file", default));
    }

    // ---- 8. parity: the POST host still sends an attachment

    [Fact]
    public async Task The_post_download_stays_an_attachment_even_with_inline()
    {
        var key = Folder + "/a1.pdf";
        var http = Http("");
        http.Request.Method = "POST";
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["key"] = key });
        var host = new ActionHostController(Engine(1, true, key).Actions, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = http } };
        var result = Assert.IsType<FileStreamResult>(await host.Run("desk.ticket.file", null, default));
        Assert.Equal("a1.pdf", result.FileDownloadName);                                // MVC writes Content-Disposition: attachment for a named file
        Assert.True(string.IsNullOrEmpty(http.Response.Headers.ContentDisposition.ToString()));
    }

    [Fact]
    public async Task The_outcome_of_an_inline_download_is_marked_inline_and_of_a_plain_one_is_not()
    {
        var key = Folder + "/a1.pdf";
        var (_, scopes, _) = Engine(1, true, key);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["key"] = key };
        var inline = await new FileDownloadAction(scopes).ExecuteAsync(new ActionInvocation(values, "en", ["Staff"], "hamid", P("""{ "prefix": "m/desk/ticket", "inline": true }""")), default);
        var plain = await new FileDownloadAction(scopes).ExecuteAsync(new ActionInvocation(values, "en", ["Staff"], "hamid", P("""{ "prefix": "m/desk/ticket" }""")), default);
        Assert.True(inline.File!.Inline);
        Assert.False(plain.File!.Inline);
        Assert.False(new PEMS.Web.Definitions.FileResult([1], "a.pdf", "application/pdf").Inline);           // every other producer of a file is unchanged
    }

    // ---- 9. inline is a boolean

    [Theory]
    [InlineData("""{ "prefix": "m/desk/ticket", "inline": true }""", null)]
    [InlineData("""{ "prefix": "m/desk/ticket", "inline": false }""", null)]
    [InlineData("""{ "prefix": "m/desk/ticket", "inline": "yes" }""", "/inline")]
    [InlineData("""{ "prefix": "m/desk/ticket", "inline": 1 }""", "/inline")]
    [InlineData("""{ "prefix": "m/desk/ticket", "inline": null }""", null)]   // no value is a setting that is not given
    public void inline_must_be_a_boolean(string parameters, string? pointer)
    {
        var errors = new FileDownloadAction(null!).ValidateParameters(P(parameters));
        if (pointer is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    // ---- ruling 1 and the owner's "more generic is better": /f/ stays the form host's; the GET of /a/{key} runs only inline downloads

    [Fact]
    public void The_f_route_stays_the_form_host_and_a_get_of_an_action_serves_only_inline_downloads()
    {
        static string? Template(Type t) => t.GetCustomAttribute<RouteAttribute>()?.Template;
        Assert.Equal("f/{key}", Template(typeof(FormHostController)));
        Assert.Equal("a/{key}", Template(typeof(ActionHostController)));

        var controllers = typeof(FormHostController).Assembly.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        Assert.Equal(new[] { typeof(FormHostController), typeof(FormOptionsController) }, controllers.Where(t => Template(t) is { } r && (r.StartsWith("f/", StringComparison.Ordinal) || r.StartsWith("/f/", StringComparison.Ordinal))));   // the form and the choices of its fields
        Assert.Empty(controllers.Where(t => Template(t) is { } r && (r.StartsWith("rf/", StringComparison.Ordinal) || r.StartsWith("/rf/", StringComparison.Ordinal))));   // no own file route

        var gets = typeof(ActionHostController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any(a => a.HttpMethods.Contains("GET"))).ToList();
        Assert.Equal([nameof(ActionHostController.Show)], gets.Select(m => m.Name));   // the one GET, of inline downloads
        Assert.NotNull(typeof(ActionHostController).GetMethod(nameof(ActionHostController.Run))!.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());   // every other run stays a POST with its token
        Assert.Null(typeof(ActionHostController).GetCustomAttribute<AllowAnonymousAttribute>());     // the global auth filter keeps it signed-in only
        Assert.All(gets, m => Assert.Null(m.GetCustomAttribute<AllowAnonymousAttribute>()));

        Assert.True(ActionHostController.Servable(P(FileAction)));
        Assert.False(ActionHostController.Servable(P(PlainDownload)));
        Assert.False(ActionHostController.Servable(P(DeleteAction)));
        Assert.False(ActionHostController.Servable(P("""{ "kind": "handler", "handler": "record.delete", "parameters": { "inline": true } }""")));
        Assert.False(ActionHostController.Servable(null));
        Assert.Equal("/a/desk.ticket.file?key=m%2Fdesk%2Fticket%2Fa1.pdf&id=4", RecordFiles.PreviewSrc("desk", "ticket", Folder + "/a1.pdf", "4"));
    }
}
