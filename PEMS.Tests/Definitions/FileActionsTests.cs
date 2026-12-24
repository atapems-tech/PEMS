using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-596 (file.upload over the guard of SCRUM-202 and the storage service) and SCRUM-615 (file.export as CSV or Excel over a grid data source); fakes only, no database.</summary>
public sealed class FileActionsTests
{
    private sealed class Guard(UploadCheckResult? answer = null) : IUploadGuard
    {
        public List<(UploadProfile Profile, string? Name, long Length)> Calls { get; } = [];
        public Task<UploadCheckResult> CheckAsync(UploadProfile profile, string? fileName, string? declaredContentType, long length, Func<Stream> openRead, CancellationToken cancellationToken = default)
        {
            Calls.Add((profile, fileName, length));
            return Task.FromResult(answer ?? UploadCheckResult.Accept(UploadPolicy.SafeFileName(fileName)));
        }
    }

    private sealed class Storage : IFileStorageService
    {
        public List<(string Folder, string Name, int Bytes)> Saved { get; } = [];
        public async Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            Saved.Add((logicalFolder, originalFileName, (int)copy.Length));
            return logicalFolder + "/" + Guid.NewGuid().ToString("N");
        }
        public Task<Stream> OpenReadAsync(string key) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    private sealed class Rows(int total, IReadOnlyCollection<string>? roles = null) : IGridDataProvider
    {
        public List<int> Pages { get; } = [];
        public string Key => "rows";
        public IReadOnlyCollection<string>? AllowedRoles => roles;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Pages.Add(request.Grid.Page);
            var items = Enumerable.Range((request.Grid.Page - 1) * request.Grid.PageSize, request.Grid.PageSize).Where(i => i < total)
                .Select(i => (object)new { name = i == 0 ? "=cmd|' /C calc'!A0" : $"Row {i}, \"quoted\"", qty = i, open = i % 2 == 0 }).ToList();
            return Task.FromResult(((IReadOnlyList<object>)items, total));
        }
    }

    private sealed class OneSource : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>(kind == "data-source" && key == "rows-grid" ? new PublishedDefinition(kind, key, appKey, 1, """{"kind":"grid","provider":"rows"}""", "h") : null);
    }

    private sealed class Access(bool allow = true) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow);
    }

    private static IServiceScopeFactory Scopes(Storage? storage = null, Rows? rows = null, bool allow = true)
    {
        var services = new ServiceCollection();
        if (storage is not null) services.AddSingleton<IFileStorageService>(storage);
        if (rows is not null) services.AddScoped(_ => new DataSourceExecutor(new OneSource(), new Access(allow), [rows]));
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static ActionInvocation Invocation(JsonObject parameters, IReadOnlyList<UploadedFile>? files = null, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Admin"], "hamid", parameters, null, null, files);

    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static UploadedFile File(string field, string name, int bytes) => new(field, name, "application/pdf", bytes, () => new MemoryStream(new byte[bytes]));

    private const string UploadJson = """{ "field": "attachment", "profile": "pdf", "folder": "vdr/comments", "required": true }""";

    // ---- 1173: image.save (an upload or a drawn PNG into the protected image store, its URL on the user's own row)

    private sealed class Images : IProtectedImageStore
    {
        public List<(string Folder, string Name, int Length)> Saved { get; } = [];
        public Task<string> SaveAsync(string folder, string originalFileName, Stream content)
        {
            Saved.Add((folder, originalFileName, (int)content.Length));
            return Task.FromResult($"/Files/Image/{folder}/{Saved.Count}{Path.GetExtension(originalFileName)}");
        }
        public Task<(Stream Content, string ContentType)?> OpenAsync(string folder, string name) => Task.FromResult<(Stream, string)?>(null);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52, 1, 2, 3, 4];

    private const string PhotoJson = """{ "field": "file", "folder": "profile-photos", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId", "user": "employee" } }""";
    private const string SignatureJson = """{ "field": "signatureDataUrl", "source": "drawn", "folder": "signatures", "row": { "entity": "Employee", "property": "SignaturePath", "owner": "EmployeeId" } }""";

    [Fact]
    public async Task Image_save_stores_an_upload_or_a_drawn_png_and_writes_its_url_on_the_user_s_own_row_only()
    {
        var db = "images-" + Guid.NewGuid();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Employees.AddRange(new Employee { EmployeeId = 11, FirstName = "Ana", LastName = "One", IsActive = true }, new Employee { EmployeeId = 12, FirstName = "Ben", LastName = "Two", IsActive = true });
            ctx.Users.AddRange(new ApplicationUser { Id = 1, UserName = "ana", FullName = "Ana", EmployeeId = 11 }, new ApplicationUser { Id = 2, UserName = "nobody", FullName = "No Employee" });
            ctx.SaveChanges();
        }
        var images = new Images();
        var scopes = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IProtectedImageStore>(images).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var guard = new Guard();
        var action = new ImageSaveAction(guard, scopes, EntityCatalog.Default());
        ActionInvocation Run(string json, string user, IReadOnlyList<UploadedFile>? files = null, params (string, string?)[] values)
            => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Viewer"], user, P(json), null, null, files);
        UploadedFile Photo(int bytes) => new("file", "me.png", "image/png", bytes, () => new MemoryStream(Png));

        var photo = await action.ExecuteAsync(Run(PhotoJson, "ana", [Photo(Png.Length)], ("id", "12")), default);   // an id in the input is ignored
        Assert.True(photo.Ok);
        Assert.Equal(UploadProfile.Image, guard.Calls.Single().Profile);
        var drawn = await action.ExecuteAsync(Run(SignatureJson, "ana", null, ("signatureDataUrl", "data:image/png;base64," + Convert.ToBase64String(Png))), default);
        Assert.True(drawn.Ok);
        Assert.Equal([("profile-photos", "me.png", Png.Length), ("signatures", "signature.png", Png.Length)], images.Saved);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            Assert.Equal("/Files/Image/profile-photos/1.png", ctx.Employees.Single(e => e.EmployeeId == 11).PhotoPath);
            Assert.Equal("/Files/Image/signatures/2.png", ctx.Employees.Single(e => e.EmployeeId == 11).SignaturePath);
            Assert.Null(ctx.Employees.Single(e => e.EmployeeId == 12).PhotoPath);
        }

        Assert.False((await action.ExecuteAsync(Run(PhotoJson, "nobody", [Photo(Png.Length)]), default)).Ok);   // no employee: refused
        Assert.True((await action.ExecuteAsync(Run(SignatureJson, "ana", null, ("signatureDataUrl", "data:image/png;base64," + Convert.ToBase64String("GIF89a-not-png!!!"u8.ToArray()))), default)).FieldErrors!.ContainsKey("signatureDataUrl"));
        Assert.True((await action.ExecuteAsync(Run(SignatureJson, "ana", null, ("signatureDataUrl", "data:image/png;base64,***")), default)).FieldErrors!.ContainsKey("signatureDataUrl"));
        Assert.True((await action.ExecuteAsync(Run(PhotoJson, "ana"), default)).FieldErrors!.ContainsKey("file"));
        var refusing = new ImageSaveAction(new Guard(UploadCheckResult.Reject(UploadErrors.ContentMismatch, "me.png")), scopes, EntityCatalog.Default());
        Assert.True((await refusing.ExecuteAsync(Run(PhotoJson, "ana", [Photo(Png.Length)]), default)).FieldErrors!.ContainsKey("file"));
        Assert.Equal(2, images.Saved.Count);

        string[] Codes(string json) => action.ValidateParameters(P(json)).Select(e => e.Pointer).ToArray();
        Assert.Empty(Codes(PhotoJson));
        Assert.Empty(Codes(SignatureJson));
        Assert.Equal(["/folder"], Codes("""{ "field": "file", "folder": "vdr", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId" } }"""));
        Assert.Equal(["/row/property"], Codes("""{ "field": "file", "folder": "signatures", "row": { "entity": "Employee", "property": "EmployeeId", "owner": "EmployeeId" } }"""));
        Assert.Equal(["/row/owner"], Codes("""{ "field": "file", "folder": "signatures", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "FirstName" } }"""));
        Assert.Equal(["/source", "/row/user"], Codes("""{ "field": "file", "source": "camera", "folder": "signatures", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId", "user": "boss" } }"""));
        Assert.Equal(["/row/entity"], Codes("""{ "field": "file", "folder": "signatures", "row": { "entity": "Nope", "property": "PhotoPath", "owner": "EmployeeId" } }"""));
    }

    // ---- 596: file.upload

    [Fact]
    public async Task An_uploaded_file_is_checked_by_the_guard_with_the_profile_of_the_definition_then_stored_and_its_key_is_returned()
    {
        var guard = new Guard();
        var storage = new Storage();
        var outcome = await new FileUploadAction(guard, Scopes(storage)).ExecuteAsync(Invocation(P(UploadJson), [File("attachment", "plan.pdf", 2048)]), default);
        Assert.True(outcome.Ok);
        Assert.Equal((UploadProfile.Pdf, "plan.pdf", 2048L), guard.Calls[0]);
        Assert.Equal(("vdr/comments", "plan.pdf", 2048), storage.Saved[0]);
        Assert.StartsWith("vdr/comments/", outcome.Returned!["key"]);
        Assert.Equal(("plan.pdf", "2048", "application/pdf"), (outcome.Returned["fileName"], outcome.Returned["size"], outcome.Returned["contentType"]));
    }

    [Fact]
    public async Task A_rejected_file_is_refused_on_its_field_with_a_text_in_both_languages_and_nothing_is_stored()
    {
        var storage = new Storage();
        var action = new FileUploadAction(new Guard(UploadCheckResult.Reject(UploadErrors.TypeNotAllowed, "run.exe")), Scopes(storage));
        var outcome = await action.ExecuteAsync(Invocation(P(UploadJson), [File("attachment", "run.exe", 100)]), default);
        Assert.False(outcome.Ok);
        var text = outcome.FieldErrors!["attachment"];
        Assert.Empty(text.MissingLanguages(["en", "fa"]));
        Assert.Contains("run.exe", text.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Empty(storage.Saved);
    }

    [Fact]
    public async Task A_smaller_limit_of_the_definition_wins_before_the_guard_is_asked()
    {
        var guard = new Guard();
        var json = """{ "field": "attachment", "profile": "pdf", "folder": "vdr/comments", "maxFileMb": 1 }""";
        var outcome = await new FileUploadAction(guard, Scopes(new Storage())).ExecuteAsync(Invocation(P(json), [File("attachment", "big.pdf", 2 * 1024 * 1024)]), default);
        Assert.False(outcome.Ok);
        Assert.Contains("1 MB", outcome.FieldErrors!["attachment"].Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Empty(guard.Calls);
    }

    [Fact]
    public async Task A_missing_file_is_a_field_error_when_required_and_an_empty_result_when_it_is_not()
    {
        var action = new FileUploadAction(new Guard(), Scopes(new Storage()));
        var required = await action.ExecuteAsync(Invocation(P(UploadJson)), default);
        Assert.Contains("attachment", required.FieldErrors!.Keys);
        var optional = await action.ExecuteAsync(Invocation(P("""{ "field": "attachment", "profile": "pdf", "folder": "vdr/comments" }""")), default);
        Assert.True(optional.Ok);
        Assert.Equal("", optional.Returned!["key"]);
    }

    [Fact]
    public async Task Only_the_file_of_the_named_field_is_read()
    {
        var storage = new Storage();
        var outcome = await new FileUploadAction(new Guard(), Scopes(storage)).ExecuteAsync(Invocation(P(UploadJson), [File("other", "x.pdf", 10), File("attachment", "mine.pdf", 20)]), default);
        Assert.True(outcome.Ok);
        Assert.Equal("mine.pdf", Assert.Single(storage.Saved).Name);
    }

    [Theory]
    [InlineData("""{ "profile": "pdf", "folder": "a" }""", "/field")]
    [InlineData("""{ "field": "f", "profile": "exe", "folder": "a" }""", "/profile")]
    [InlineData("""{ "field": "f", "profile": "licencefile", "folder": "a" }""", "/profile")]
    [InlineData("""{ "field": "f", "profile": "pdf", "folder": "../etc" }""", "/folder")]
    [InlineData("""{ "field": "f", "profile": "pdf", "folder": "a", "maxFileMb": 0 }""", "/maxFileMb")]
    [InlineData("""{ "field": "f", "profile": "pdf", "folder": "a", "x": 1 }""", "/x")]
    public void A_bad_upload_setting_is_refused_when_the_definition_is_loaded(string parameters, string pointer)
        => Assert.Contains(new FileUploadAction(new Guard(), Scopes()).ValidateParameters(P(parameters)), e => e.Pointer == pointer);

    [Fact]
    public void A_good_upload_setting_is_valid()
        => Assert.Empty(new FileUploadAction(new Guard(), Scopes()).ValidateParameters(P(UploadJson)));

    // ---- 615: file.export

    private const string ExportJson = """
        { "dataSource": "rows-grid", "format": "csv", "fileName": "stock",
          "columns": [ { "field": "name", "header": { "en": "Name", "fa": "نام" } }, { "field": "qty", "header": { "en": "Qty", "fa": "تعداد" } }, { "field": "open", "header": { "en": "Open", "fa": "باز" } } ] }
        """;

    [Fact]
    public async Task A_csv_export_reads_every_page_with_the_rights_of_the_user_and_writes_headers_and_quoted_rows()
    {
        var rows = new Rows(1200);
        var outcome = await new FileExportAction(Scopes(rows: rows)).ExecuteAsync(Invocation(P(ExportJson)), default);
        Assert.True(outcome.Ok);
        Assert.Equal([1, 2, 3], rows.Pages);                                              // 500 + 500 + 200
        var file = outcome.File!;
        Assert.StartsWith("stock-", file.FileName);
        Assert.EndsWith(".csv", file.FileName);
        Assert.StartsWith("text/csv", file.ContentType);
        Assert.Equal([0xEF, 0xBB, 0xBF], file.Bytes.Take(3));                              // BOM, so Excel reads Persian as UTF-8
        var lines = Encoding.UTF8.GetString(file.Bytes, 3, file.Bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("\"Name\",\"Qty\",\"Open\"", lines[0]);
        Assert.Equal(1201, lines.Length);                                                  // header + 1200 rows
        Assert.Equal("\"Row 1, \"\"quoted\"\"\",\"1\",\"false\"", lines[2]);              // commas and quotes survive
    }

    [Fact]
    public async Task A_cell_that_a_spreadsheet_would_run_as_a_formula_is_written_as_text()
    {
        var outcome = await new FileExportAction(Scopes(rows: new Rows(3))).ExecuteAsync(Invocation(P(ExportJson)), default);
        var text = Encoding.UTF8.GetString(outcome.File!.Bytes);
        Assert.Contains("\"'=cmd|' /C calc'!A0\"", text);
        Assert.Equal("'=1+1", FileExportAction.Safe("=1+1"));
        Assert.Equal("'@SUM(A1)", FileExportAction.Safe("@SUM(A1)"));
        Assert.Equal("'-5", FileExportAction.Safe("-5"));
        Assert.Equal("plain", FileExportAction.Safe("plain"));
    }

    [Fact]
    public async Task An_excel_export_is_a_workbook_with_bold_headers_and_text_cells()
    {
        var json = ExportJson.Replace("\"csv\"", "\"xlsx\"").Replace("\"fileName\": \"stock\",", "\"fileName\": \"stock\", \"maxRows\": 7,");
        var outcome = await new FileExportAction(Scopes(rows: new Rows(7))).ExecuteAsync(Invocation(P(json), null, ("q", "pump")), default);
        Assert.True(outcome.Ok);
        Assert.EndsWith(".xlsx", outcome.File!.FileName);
        using var workbook = new XLWorkbook(new MemoryStream(outcome.File.Bytes));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(("Name", "Qty", true), (sheet.Cell(1, 1).GetString(), sheet.Cell(1, 2).GetString(), sheet.Cell(1, 1).Style.Font.Bold));
        Assert.Equal(8, sheet.LastRowUsed()!.RowNumber());                                // header + 7 rows
        Assert.Equal("Row 3, \"quoted\"", sheet.Cell(5, 1).GetString());
    }

    [Fact]
    public async Task A_filter_that_matches_more_rows_than_maxRows_is_refused_with_the_count_never_cut_silently()
    {
        var json = ExportJson.Replace("\"fileName\": \"stock\",", "\"fileName\": \"stock\", \"maxRows\": 7,");
        var outcome = await new FileExportAction(Scopes(rows: new Rows(100))).ExecuteAsync(Invocation(P(json), null, ("q", "pump")), default);
        Assert.False(outcome.Ok);
        Assert.Null(outcome.File);
        Assert.Equal("Export limited to 7 rows; the current filter matches 100. Narrow the filter and try again.", outcome.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Contains("100", outcome.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("fa")));
    }

    // SCRUM-1384: a csv or a workbook has no most of its own
    [Theory]
    [InlineData("csv")]
    [InlineData("xlsx")]
    public async Task An_export_without_maxRows_writes_every_row_to_a_file_on_disk(string format)
    {
        var rows = new Rows(6200);
        var outcome = await new FileExportAction(Scopes(rows: rows)).ExecuteAsync(Invocation(P(ExportJson.Replace("\"csv\"", $"\"{format}\""))), default);
        Assert.True(outcome.Ok);
        Assert.Equal(13, rows.Pages.Count);
        var file = Assert.IsType<FileStream>(outcome.File!.Content);
        if (format == "csv") Assert.Equal(6201, Encoding.UTF8.GetString(outcome.File.Bytes).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        else
        {
            using var workbook = new XLWorkbook(new MemoryStream(outcome.File.Bytes));
            Assert.Equal((6201, "Row 6199, \"quoted\""), (workbook.Worksheet(1).LastRowUsed()!.RowNumber(), workbook.Worksheet(1).Cell(6201, 1).GetString()));
        }
        await file.DisposeAsync();
        Assert.False(System.IO.File.Exists(file.Name));   // nothing stays behind
    }

    [Fact]
    public void No_shipped_csv_or_workbook_export_stops_at_a_number()
    {
        var files = Directory.GetFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories).Select(f => JsonNode.Parse(System.IO.File.ReadAllText(f))?["payload"]?["actions"] as JsonObject).OfType<JsonObject>();
        var exports = files.SelectMany(a => a).Select(a => a.Value?["payload"]).Where(a => (string?)a?["handler"] == FileExportAction.HandlerKey).Select(a => a!["parameters"]!).ToList();
        Assert.NotEmpty(exports);
        Assert.All(exports, p => Assert.True((string?)p["format"] == "pdf" || p["maxRows"] is null, (string?)p["dataSource"]));
    }

    [Fact]
    public async Task A_headers_are_in_the_language_of_the_request()
    {
        var fa = Invocation(P(ExportJson)) with { Culture = "fa" };
        var outcome = await new FileExportAction(Scopes(rows: new Rows(1))).ExecuteAsync(fa, default);
        Assert.Contains("\"نام\"", Encoding.UTF8.GetString(outcome.File!.Bytes));
    }

    // ---- SCRUM-228: dates as the grid shows them, and a right-to-left sheet for a right-to-left language

    [Theory]
    [InlineData("2026-12-09T00:00:00", "en", "2026-12-09")]
    [InlineData("2026-12-09", "en", "2026-12-09")]
    [InlineData("2026-12-09T00:00:00", "fa", "1405/09/18")]                // a date in Persian is Jalali, as the grid's date column
    [InlineData("2026-12-09T14:30:12.123", "en", "2026-12-09 14:30")]
    [InlineData("2026-12-09T14:30:00+03:30", "fa", "2026-12-09 14:30")]     // the clock time as written, no time-zone shift
    [InlineData("2026-12-09T23:15:00Z", "en", "2026-12-09 23:15")]
    [InlineData("Row 1", "fa", "Row 1")]
    [InlineData("2026-12-09 rev A", "en", "2026-12-09 rev A")]            // a text that only starts with a date stays as it is
    [InlineData("1405/09/18", "fa", "1405/09/18")]
    public void An_exported_date_is_written_as_the_grid_shows_it_never_as_raw_iso(string value, string culture, string expected)
        => Assert.Equal(expected, FileExportAction.CellText(JsonValue.Create(value), System.Globalization.CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void Numbers_and_flags_keep_their_text()
    {
        var en = System.Globalization.CultureInfo.GetCultureInfo("en");
        Assert.Equal("12", FileExportAction.CellText(JsonValue.Create(12), en));
        Assert.Equal("true", FileExportAction.CellText(JsonValue.Create(true), en));
        Assert.Equal("", FileExportAction.CellText(null, en));
    }

    [Fact]
    public async Task A_persian_excel_export_is_a_right_to_left_sheet_and_an_english_one_is_not()
    {
        var json = ExportJson.Replace("\"csv\"", "\"xlsx\"");
        var fa = await new FileExportAction(Scopes(rows: new Rows(3))).ExecuteAsync(Invocation(P(json)) with { Culture = "fa" }, default);
        using (var workbook = new XLWorkbook(new MemoryStream(fa.File!.Bytes)))
        {
            var sheet = workbook.Worksheet(1);
            Assert.True(sheet.RightToLeft);
            Assert.Equal("نام", sheet.Cell(1, 1).GetString());
        }
        var en = await new FileExportAction(Scopes(rows: new Rows(3))).ExecuteAsync(Invocation(P(json)), default);
        using (var workbook = new XLWorkbook(new MemoryStream(en.File!.Bytes)))
            Assert.False(workbook.Worksheet(1).RightToLeft);
    }

    [Fact]
    public async Task A_user_who_may_not_read_the_data_source_gets_no_file()
    {
        var denied = await new FileExportAction(Scopes(rows: new Rows(5), allow: false)).ExecuteAsync(Invocation(P(ExportJson)), default);
        Assert.False(denied.Ok);
        Assert.Null(denied.File);
        var roleBound = await new FileExportAction(Scopes(rows: new Rows(5, ["Auditor"]))).ExecuteAsync(Invocation(P(ExportJson)), default);   // the provider's own roles apply (the user has Admin only)
        Assert.False(roleBound.Ok);
        var missing = await new FileExportAction(Scopes(rows: new Rows(5))).ExecuteAsync(Invocation(P(ExportJson.Replace("rows-grid", "nope"))), default);
        Assert.False(missing.Ok);
    }

    [Theory]
    [InlineData("""{ "format": "csv", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""", "/dataSource")]
    [InlineData("""{ "dataSource": "d", "format": "docx", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""", "/format")]   // pdf is a format since SCRUM-800
    [InlineData("""{ "dataSource": "d", "format": "csv", "columns": [] }""", "/columns")]
    [InlineData("""{ "dataSource": "d", "format": "csv", "columns": [ { "header": { "en": "A", "fa": "آ" } } ] }""", "/columns/0/field")]
    [InlineData("""{ "dataSource": "d", "format": "csv", "columns": [ { "field": "a", "header": { "en": "A" } } ] }""", "/columns/0/header")]
    [InlineData("""{ "dataSource": "d", "format": "csv", "fileName": "../x", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""", "/fileName")]
    [InlineData("""{ "dataSource": "d", "format": "csv", "maxRows": 999999, "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""", "/maxRows")]
    public void A_bad_export_setting_is_refused_when_the_definition_is_loaded(string parameters, string pointer)
        => Assert.Contains(new FileExportAction(Scopes()).ValidateParameters(P(parameters)), e => e.Pointer == pointer);

    [Fact]
    public void A_good_export_setting_is_valid()
        => Assert.Empty(new FileExportAction(Scopes()).ValidateParameters(P(ExportJson)));

    // ---- SCRUM-800: PDF output from the same definition

    [Fact]
    public async Task A_pdf_export_returns_a_pdf_built_from_the_columns_with_the_rights_of_the_user()
    {
        var json = ExportJson.Replace("\"format\": \"csv\"", "\"format\": \"pdf\", \"title\": { \"en\": \"Stock\", \"fa\": \"موجودی\" }");
        Assert.Empty(new FileExportAction(Scopes()).ValidateParameters(P(json)));
        var outcome = await new FileExportAction(Scopes(rows: new Rows(30))).ExecuteAsync(Invocation(P(json)), default);
        Assert.True(outcome.Ok);
        Assert.Equal("application/pdf", outcome.File!.ContentType);
        Assert.EndsWith(".pdf", outcome.File.FileName);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(outcome.File.Bytes, 0, 4));
        var denied = await new FileExportAction(Scopes(rows: new Rows(5), allow: false)).ExecuteAsync(Invocation(P(json)), default);
        Assert.False(denied.Ok);                                                           // the data source permission still decides
    }

    [Fact]
    public void A_pdf_setting_is_checked_when_the_definition_is_loaded()
    {
        Assert.Contains(new FileExportAction(Scopes()).ValidateParameters(P(ExportJson.Replace("\"format\": \"csv\"", "\"format\": \"pdf\", \"landscape\": 1"))), e => e.Pointer == "/landscape");
        Assert.Contains(new FileExportAction(Scopes()).ValidateParameters(P(ExportJson.Replace("\"format\": \"csv\"", "\"format\": \"doc\""))), e => e.Pointer == "/format");
    }

    // ---- SCRUM-801: the file of a record is served only when the user may read that record

    private sealed class ReadableStorage : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    private const string DownloadJson = """{ "prefix": "vdr/comments", "authorizeBy": { "dataSource": "rows-grid", "filter": "fileKey" } }""";

    private static IServiceScopeFactory DownloadScopes(Rows rows, bool allow)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFileStorageService>(new ReadableStorage());
        services.AddScoped(_ => new DataSourceExecutor(new OneSource(), new Access(allow), [rows]));
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    [Fact]
    public async Task A_file_is_downloaded_only_when_the_user_may_read_the_record_that_owns_it()
    {
        var download = (Rows rows, bool allow) => new FileDownloadAction(DownloadScopes(rows, allow)).ExecuteAsync(Invocation(P(DownloadJson), null, ("key", "vdr/comments/ab12.pdf")), default);
        var owned = await download(new Rows(1), true);
        Assert.True(owned.Ok);
        Assert.Equal([1, 2, 3], owned.File!.Bytes);
        Assert.False((await download(new Rows(0), true)).Ok);                              // no record of this user's view owns the file
        Assert.False((await download(new Rows(1), false)).Ok);                             // the user may not open the data source of the record
        Assert.False((await new FileDownloadAction(DownloadScopes(new Rows(1), true)).ExecuteAsync(Invocation(P(DownloadJson), null, ("key", "vdr/other/ab12.pdf")), default)).Ok);   // outside the folder
    }

    // ---- SCRUM-1250 (use train 1): a column's own date format, and an export a link downloads (GET), for the letter compliance CSV ----

    [Fact]
    public void A_column_with_a_date_format_writes_the_gregorian_date_in_both_languages()
    {
        var en = System.Globalization.CultureInfo.GetCultureInfo("en");
        var fa = System.Globalization.CultureInfo.GetCultureInfo("fa");
        Assert.Equal("2026-12-18 14:05:09", FileExportAction.CellText(JsonValue.Create("2026-12-18T14:05:09.123"), en, "yyyy-MM-dd HH:mm:ss"));
        // the old CSV wrote DateTime.ToString with the request culture, which keeps the Gregorian calendar for Persian (Program.cs): never the Jalali year of the cached "fa" culture
        Assert.Equal("2026-12-18 14:05:09", FileExportAction.CellText(JsonValue.Create("2026-12-18T14:05:09"), fa, "yyyy-MM-dd HH:mm:ss"));
        Assert.Equal("Row 1", FileExportAction.CellText(JsonValue.Create("Row 1"), en, "yyyy-MM-dd"));
    }

    [Fact]
    public void The_date_format_of_a_column_and_get_are_checked()
    {
        var action = new FileExportAction(null!);
        string[] Codes(string json) => action.ValidateParameters(P(json)).Select(e => e.Pointer).ToArray();
        Assert.Empty(Codes("""{ "dataSource": "x", "format": "csv", "get": true, "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" }, "format": "yyyy-MM-dd HH:mm:ss" } ] }"""));
        Assert.Equal(["/columns/0/format"], Codes("""{ "dataSource": "x", "format": "csv", "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" }, "format": "{0}" } ] }"""));
        Assert.Equal(["/get"], Codes("""{ "dataSource": "x", "format": "csv", "get": "yes", "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" } } ] }"""));
        Assert.Empty(Codes("""{ "dataSource": "x", "format": "csv", "fileNameFrom": { "dataSource": "h", "field": "number", "suffix": "-compliance" }, "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" } } ] }"""));
        Assert.Equal(["/fileNameFrom"], Codes("""{ "dataSource": "x", "format": "csv", "fileNameFrom": { "dataSource": "h", "field": "a.b" }, "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" } } ] }"""));
        Assert.Equal(["/fileNameFrom"], Codes("""{ "dataSource": "x", "format": "csv", "fileNameFrom": { "dataSource": "h", "field": "n", "suffix": "/x" }, "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" } } ] }"""));
        Assert.Equal(["/fileNameFrom"], Codes("""{ "dataSource": "x", "format": "csv", "fileNameFrom": { "field": "n" }, "columns": [ { "field": "when", "header": { "en": "When", "fa": "زمان" } } ] }"""));
    }

    [Fact]
    public async Task An_export_named_from_a_record_takes_its_name_from_the_first_row_and_is_refused_without_one()
    {
        var json = ExportJson.Replace("\"fileName\": \"stock\",", "\"fileName\": \"stock\", \"fileNameFrom\": { \"dataSource\": \"rows-grid\", \"field\": \"qty\", \"suffix\": \"-compliance\" },");
        var named = await new FileExportAction(Scopes(rows: new Rows(3))).ExecuteAsync(Invocation(P(json)), default);
        Assert.True(named.Ok);
        Assert.Equal("0-compliance.csv", named.File!.FileName);                                   // no date: the record names the file
        var none = await new FileExportAction(Scopes(rows: new Rows(0))).ExecuteAsync(Invocation(P(json)), default);
        Assert.False(none.Ok);                                                                      // no record (or one the user may not read): no file, a GET answers not found
        Assert.Null(none.File);
        Assert.Equal("1405_001_A_B", FileExportAction.FileNamePart(" 1405/001\\A:B "));
    }

    [Fact]
    public void Only_an_export_that_declares_get_is_downloaded_by_a_link()
    {
        Assert.True(PEMS.Web.Controllers.ActionHostController.ExportByGet(P("""{ "kind": "handler", "handler": "file.export", "parameters": { "dataSource": "x", "get": true } }""")));
        Assert.False(PEMS.Web.Controllers.ActionHostController.ExportByGet(P("""{ "kind": "handler", "handler": "file.export", "parameters": { "dataSource": "x" } }""")));
        Assert.False(PEMS.Web.Controllers.ActionHostController.ExportByGet(P("""{ "kind": "handler", "handler": "record.delete", "parameters": { "get": true } }""")));
        Assert.False(PEMS.Web.Controllers.ActionHostController.ExportByGet(null));
    }

    [Fact]
    public void The_staged_import_template_and_error_report_are_downloaded_by_a_link_and_the_review_buttons_have_their_forms()
    {
        foreach (var handler in new[] { "record.import.template", "record.import.errors" })
        {
            Assert.True(PEMS.Web.Controllers.ActionHostController.ExportByGet(P("{ \"kind\": \"handler\", \"handler\": \"" + handler + "\", \"parameters\": { \"get\": true } }")));
            Assert.False(PEMS.Web.Controllers.ActionHostController.ExportByGet(P("{ \"kind\": \"handler\", \"handler\": \"" + handler + "\", \"parameters\": { } }")));
        }
        foreach (var import in new[] { "mdr-import", "vdr-import" })
        {
            foreach (var verb in new[] { "template", "errors" })
            {
                var parameters = ShippedDefinitions.Payload("action", import + "-" + verb)["parameters"]!.AsObject();
                Assert.True(FileExportAction.IsGet(parameters));
                Assert.Empty((verb == "template" ? new StagedImportTemplateAction(null!).ValidateParameters(parameters) : new StagedImportErrorsAction(null!).ValidateParameters(parameters)));
            }
            foreach (var verb in new[] { "commit", "discard", "reject" })
                Assert.Equal(import + "-" + verb, (string?)ShippedDefinitions.Payload("form", import + "-" + verb)["actionKey"]);
        }
        var review = ShippedDefinitions.Text("page", "staged-import-review");
        Assert.Contains("/a/{{params.import|url}}-template", review);
        Assert.Contains("/a/{{params.import|url}}-errors?id=", review);
    }

    [Fact]
    public void The_letter_compliance_csv_is_a_link_export_of_the_letter_audit_rows_with_the_old_columns()
    {
        var action = ShippedDefinitions.Payload("action", "letter-compliance-csv");
        Assert.Equal(FileExportAction.HandlerKey, (string?)action["handler"]);
        var p = action["parameters"]!.AsObject();
        Assert.Empty(new FileExportAction(null!).ValidateParameters(p));
        Assert.True(FileExportAction.IsGet(p));
        Assert.Equal("csv", (string?)p["format"]);
        Assert.Equal("letter-history-audit", (string?)p["dataSource"]);
        Assert.Equal("letter-history-head", (string?)p["fileNameFrom"]!["dataSource"]);           // {letter number}-compliance.csv, as the old operation named it
        Assert.Equal("number", (string?)p["fileNameFrom"]!["field"]);
        Assert.Equal("-compliance", (string?)p["fileNameFrom"]!["suffix"]);
        Assert.Equal("correspondence.letter", (string?)ShippedDefinitions.Payload("data-source", "letter-history-head")["parameters"]!["recordType"]);
        Assert.Equal(["Timestamp", "Actor", "Category", "Event", "Detail"], p["columns"]!.AsArray().Select(c => (string?)c!["header"]!["en"]).ToArray());
        Assert.Equal("yyyy-MM-dd HH:mm:ss", (string?)p["columns"]![0]!["format"]);
        Assert.Equal("rows-pipeline", (string?)ShippedDefinitions.Payload("data-source", "letter-history-audit")["provider"]);   // the rows the history page shows, under the same check
        Assert.False(ShippedDefinitions.Exists("data-source", "letter-compliance-csv"));
        Assert.Contains("/a/letter-compliance-csv?f.id=", ShippedDefinitions.Text("page", "letter-history"));
    }
}
