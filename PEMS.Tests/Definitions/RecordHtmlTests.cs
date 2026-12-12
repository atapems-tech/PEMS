using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Uploads;
using PEMS.Infrastructure.FileStorage;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1298 (E2 IB7a): <see cref="RecordHtml"/>, the rich-text step of a model record write. A field with <c>format: html</c> is untrusted HTML,
/// cleaned by the same <see cref="RichTextSanitizerService"/> as forms and letters, with the empty-editor rule of <see cref="FormValueSanitizer"/>;
/// every other field is stored as posted. Synthetic data only (desk.ticket).
/// </summary>
public class RecordHtmlTests
{
    private static readonly RichTextSanitizerService Sanitizer = new();

    private static readonly string[] HtmlFields = ["body"];

    private static Dictionary<string, object?> Row(params (string Field, object? Value)[] values)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (field, value) in values) row[field] = value;
        return row;
    }

    // 1. the cases of RichTextFieldTests.Sanitize_removes_scripts_handlers_and_unsafe_urls, applied to a model field on save
    [Theory]
    [InlineData("<p>ok</p><script>alert(1)</script>", "<script")]
    [InlineData("<img src=\"x\" onerror=\"alert(1)\">", "onerror")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "javascript:")]
    [InlineData("<a href=\"JaVaScRiPt:alert(1)\">x</a>", "alert(1)")]
    [InlineData("<a href=\"vbscript:msgbox(1)\">x</a>", "vbscript:")]
    [InlineData("<img src=\"data:image/svg+xml;base64,PHN2Zz4=\">", "data:")]
    [InlineData("<svg onload=\"alert(1)\"></svg>", "<svg")]
    [InlineData("<iframe src=\"https://example.com\"></iframe>", "<iframe")]
    [InlineData("<form action=\"/x\"><input name=\"p\"></form>", "<input")]
    [InlineData("<p style=\"background:url(javascript:alert(1))\">x</p>", "javascript")]
    [InlineData("<p style=\"position:fixed;top:0\">x</p>", "position")]
    [InlineData("<div onclick=\"alert(1)\">x</div>", "onclick")]
    [InlineData("<object data=\"x.swf\"></object>", "<object")]
    [InlineData("<p>x</p><style>body{display:none}</style>", "<style")]
    public void Scripts_handlers_and_unsafe_urls_are_removed_on_save(string html, string forbidden)
    {
        Assert.DoesNotContain(forbidden, RecordHtml.Clean(Sanitizer, html), StringComparison.OrdinalIgnoreCase);

        var row = Row(("body", html));
        RecordHtml.Clean(Sanitizer, HtmlFields, row);
        Assert.DoesNotContain(forbidden, (string)row["body"]!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Right_to_left_and_left_to_right_formatting_survives_the_save()
    {
        var clean = RecordHtml.Clean(Sanitizer, "<p class=\"ql-direction-rtl ql-align-right\" dir=\"rtl\">سلام <strong>desk</strong></p><p dir=\"ltr\">Hello <em>world</em></p>");
        Assert.Contains("class=\"ql-direction-rtl ql-align-right\"", clean);
        Assert.Contains("dir=\"rtl\"", clean);
        Assert.Contains("سلام <strong>desk</strong>", clean);
        Assert.Contains("dir=\"ltr\"", clean);
        Assert.Contains("<em>world</em>", clean);
    }

    // 2. the empty-editor rule of FormValueSanitizer
    [Theory]
    [InlineData("<p><br></p>")]
    [InlineData("<p>   </p><p><br></p>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("")]
    [InlineData(null)]
    public void An_empty_editor_value_saves_as_empty_so_required_sees_it(string? posted)
    {
        Assert.Equal(string.Empty, RecordHtml.Clean(Sanitizer, posted));

        var row = Row(("body", posted));
        RecordHtml.Clean(Sanitizer, HtmlFields, row);
        Assert.Equal(string.Empty, row["body"]);
        Assert.True(RecordHtml.IsEmpty(Sanitizer, posted));
    }

    // 3.
    [Fact]
    public void An_image_only_value_is_kept()
    {
        var row = Row(("body", "<p><img src=\"/uploads/editor/a.png\"></p>"));
        RecordHtml.Clean(Sanitizer, HtmlFields, row);
        Assert.Contains("<img", (string)row["body"]!);
        Assert.False(RecordHtml.IsEmpty(Sanitizer, "<p><img src=\"/uploads/editor/a.png\"></p>"));
    }

    // 4. parity: a field without format html (plain text, a number, a field the row does not carry) is untouched
    [Fact]
    public void A_plain_text_field_is_saved_as_posted()
    {
        var row = Row(("title", "<b>as typed</b> ۱۲"), ("remark", "<script>shown encoded, never as HTML</script>"), ("priority", 3), ("body", "<p>متن</p><script>alert(2)</script>"));
        RecordHtml.Clean(Sanitizer, ["body", "summary"], row);

        Assert.Equal("<b>as typed</b> ۱۲", row["title"]);
        Assert.Equal("<script>shown encoded, never as HTML</script>", row["remark"]);
        Assert.Equal(3, row["priority"]);
        Assert.False(row.ContainsKey("summary"));                       // a field not posted is not added
        Assert.Equal("<p>متن</p>", row["body"]);

        Assert.Equal("<b>x</b>", RecordHtml.Clean(Sanitizer, null, "<b>x</b>"));
        Assert.Equal("<b>x</b>", RecordHtml.Clean(Sanitizer, "plain", "<b>x</b>"));
        Assert.Equal("<b>x</b>", RecordHtml.Clean(Sanitizer, "HTML", "<b>x</b><script>y</script>"));
    }

    // 5. letters embed /Files/Image/letter-images/<name> (LetterComposeFormOperations.EditorImageAsync); the editor image of a model field uses the same address
    [Fact]
    public void A_protected_image_address_survives_the_sanitizer()
    {
        var clean = RecordHtml.Clean(Sanitizer, "<p dir=\"rtl\">نقشه<img src=\"/Files/Image/letter-images/x.png\" alt=\"x\"></p>");
        Assert.Contains("src=\"/Files/Image/letter-images/x.png\"", clean);
        Assert.Contains("نقشه", clean);
    }

    // the grid column of an html field shows plain text (the binding of A13 calls this)
    [Fact]
    public void The_plain_text_of_a_value_has_no_tags_and_keeps_its_lines()
    {
        Assert.Equal("سلام desk\nHello & bye", RecordHtml.PlainText(Sanitizer, "<p dir=\"rtl\">سلام <strong>desk</strong></p><p>Hello &amp; bye</p><script>alert(1)</script>"));
        Assert.Equal(string.Empty, RecordHtml.PlainText(Sanitizer, "<p><br></p>"));
        Assert.Equal(string.Empty, RecordHtml.PlainText(Sanitizer, null));
    }

    [Fact]
    public void IsHtml_reads_the_field_format()
    {
        Assert.True(RecordHtml.IsHtml("html"));
        Assert.True(RecordHtml.IsHtml("Html"));
        Assert.False(RecordHtml.IsHtml(null));
        Assert.False(RecordHtml.IsHtml("markdown"));
    }

    // ---- SCRUM-1294 (IB7b): editor.image, the picture button of a rich-text field with images: true

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    /// <summary>A store that keeps what it was given and answers the address the real store gives.</summary>
    private sealed class Images : IProtectedImageStore
    {
        public List<(string Folder, string Name, int Length)> Saved { get; } = [];

        public async Task<string> SaveAsync(string folder, string originalFileName, Stream content)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            Saved.Add((folder, originalFileName, (int)copy.Length));
            return "/Files/Image/" + folder + "/0f8fad5b-d9cb-469f-a165-70867728950e.png";
        }

        public Task<(Stream Content, string ContentType)?> OpenAsync(string folder, string name) => Task.FromResult<(Stream, string)?>(null);
    }

    private static UploadGuard Guard() => new(new UploadOptions { MaxFileSizeMb = 25 }, new NoMalwareScanner());

    private static ActionInvocation Post(params UploadedFile[] files)
        => new(new Dictionary<string, string?>(), "en", ["Desk.Agent"], "desk.agent", JsonNode.Parse("""{ "upload": { "profile": "image", "maxFileMb": 10 } }""")!.AsObject(), Files: files);

    private static UploadedFile Picture(string name, byte[] bytes, long? length = null) => new(EditorImageAction.Field, name, "image/png", length ?? bytes.Length, () => new MemoryStream(bytes));

    [Fact]
    public async Task Editor_image_stores_through_the_protected_image_store_and_returns_its_address_as_result()
    {
        var images = new Images();
        var outcome = await new EditorImageAction(Guard(), images, null!).ExecuteAsync(Post(Picture("site plan.png", Png)), default);
        Assert.True(outcome.Ok);
        Assert.Equal("/Files/Image/letter-images/0f8fad5b-d9cb-469f-a165-70867728950e.png", outcome.Returned!["result"]);   // what /a/{key} passes on and pems-rte.js embeds
        var (folder, _, length) = Assert.Single(images.Saved);
        Assert.Equal((ProtectedImageStore.LetterImages, Png.Length), (folder, length));
        Assert.Contains("/Files/Image/letter-images/", RecordHtml.Clean(Sanitizer, $"<p><img src=\"{outcome.Returned["result"]}\"></p>"));   // and the sanitizer keeps it
    }

    [Fact]
    public async Task Editor_image_refuses_a_file_that_is_not_an_image_or_is_too_large()
    {
        var images = new Images();
        var action = new EditorImageAction(Guard(), images, null!);
        var pdf = await action.ExecuteAsync(Post(Picture("drawing.pdf", "%PDF-1.7"u8.ToArray())), default);
        Assert.False(pdf.Ok);
        Assert.Equal(EditorImageAction.NotAPicture, pdf.FieldErrors![EditorImageAction.Field]);
        var disguised = await action.ExecuteAsync(Post(Picture("drawing.png", "%PDF-1.7"u8.ToArray())), default);   // the content is not a picture
        Assert.Equal(EditorImageAction.NotAPicture, disguised.FieldErrors![EditorImageAction.Field]);
        var large = await action.ExecuteAsync(Post(Picture("scan.png", Png, length: 11L * 1024 * 1024)), default);
        Assert.Equal("The picture is larger than 10 MB.", DefaultTexts.In(large.FieldErrors![EditorImageAction.Field], "en"));
        Assert.Equal("حجم تصویر بیش از 10 مگابایت است.", DefaultTexts.In(large.FieldErrors[EditorImageAction.Field], "fa"));
        Assert.Empty(images.Saved);
    }

    [Fact]
    public async Task Editor_image_with_no_file_is_refused()
    {
        var images = new Images();
        var action = new EditorImageAction(Guard(), images, null!);
        foreach (var outcome in new[] { await action.ExecuteAsync(Post(), default), await action.ExecuteAsync(Post(Picture("empty.png", [])), default) })
        {
            Assert.False(outcome.Ok);
            Assert.Equal("Choose a picture.", DefaultTexts.In(outcome.FieldErrors![EditorImageAction.Field], "en"));
            Assert.Equal("یک تصویر انتخاب کنید.", DefaultTexts.In(outcome.FieldErrors[EditorImageAction.Field], "fa"));
        }
        Assert.Empty(images.Saved);
    }

    [Fact]
    public async Task An_editor_image_is_served_by_its_get_address()
    {
        // the real guard and store: the address returned opens the stored picture, as GET /Files/Image/{folder}/{name} serves it (signed-in only, FilesController)
        var root = Path.Combine(Path.GetTempPath(), "pems-editor-image-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProtectedImageStore(new LocalFileStorageProvider(root), Path.Combine(root, "wwwroot"));
            var outcome = await new EditorImageAction(Guard(), store, null!).ExecuteAsync(Post(Picture("site plan.png", Png)), default);
            var address = outcome.Returned!["result"]!;
            Assert.Matches(@"^/Files/Image/letter-images/[0-9a-f\-]{36}\.png$", address);
            var opened = await store.OpenAsync(ProtectedImageStore.LetterImages, address.Split('/').Last());
            Assert.NotNull(opened);
            Assert.Equal("image/png", opened!.Value.ContentType);
            await opened.Value.Content.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Editor_image_checks_its_parameters_and_is_registered()
    {
        var action = new EditorImageAction(Guard(), new Images(), null!);
        Assert.Empty(action.ValidateParameters(JsonNode.Parse("""{ "upload": { "profile": "image", "maxFileMb": 10 } }""")!.AsObject()));
        Assert.Empty(action.ValidateParameters(null));
        var derived = EditorImageAction.Definition("desk", "ticket");   // the derived m.x.image
        Assert.Equal(("editor.image", "desk.ticket.write"), ((string?)derived["handler"], (string?)derived["permission"]));
        Assert.Equal("desk.ticket", (string?)derived["parameters"]!["recordType"]);
        Assert.Equal("desk.ticket.read", (string?)EditorImageAction.Definition("desk", "ticket", ["create", "edit"])["permission"]);   // G-CE: split rights, read gates, the run checks create or edit
        Assert.Equal("desk.ticket.read", (string?)EditorImageAction.Definition("desk", "ticket", ["create"])["permission"]);
        Assert.Single(action.ValidateParameters(JsonNode.Parse("""{ "recordType": "Desk" }""")!.AsObject()), e => e.Pointer == "/recordType");
        Assert.Empty(action.ValidateParameters(derived["parameters"]!.AsObject()));
        Assert.Equal(["/upload/profile", "/upload/maxFileMb", "/field"],
            action.ValidateParameters(JsonNode.Parse("""{ "upload": { "profile": "attachment", "maxFileMb": 50 }, "field": "x" }""")!.AsObject()).Select(e => e.Pointer).Order(StringComparer.Ordinal).Reverse());
        var services = new ServiceCollection();
        EngineRegistrations.AddModelEngines(services);
        Assert.Single(services, d => d.ServiceType == typeof(IActionHandler) && d.ImplementationType == typeof(EditorImageAction) && d.Lifetime == ServiceLifetime.Singleton);
    }

    // ---- SCRUM-1302 (G-CE): with split rights a creator adds pictures while creating, and an editor while editing

    private const string SplitTicket = """
        { "rights": ["create", "edit"], "titleField": "title",
          "fields": [ { "slug": "title", "type": "text", "maxLength": 100, "title": { "en": "Title", "fa": "عنوان" } } ] }
        """;

    /// <summary>Grants the permissions it is given, and no other.</summary>
    private sealed class Grants(params string[] granted) : PEMS.Application.Definitions.IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(granted.Contains(permission, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("desk.ticket.create", true)]
    [InlineData("desk.ticket.edit", true)]
    [InlineData("desk.ticket.read", false)]
    public async Task With_split_rights_a_picture_needs_the_create_or_the_edit_permission(string granted, bool stored)
    {
        await using var services = new ServiceCollection()
            .AddSingleton<PEMS.Application.Definitions.IDefinitionStore>(new PEMS.Tests.TestSupport.StubDefinitionStore(
                new PEMS.Application.Definitions.PublishedDefinition("model", "desk.ticket", "core", 1, SplitTicket, "h1", """{ "en": "Ticket", "fa": "تیکت" }""")))
            .AddSingleton<PEMS.Application.Definitions.IDefinitionAccess>(new Grants(granted))
            .AddScoped<RecordTypeRegistry>()
            .BuildServiceProvider();
        var images = new Images();
        var action = new EditorImageAction(Guard(), images, services.GetRequiredService<IServiceScopeFactory>());
        var parameters = EditorImageAction.Definition("desk", "ticket", ["create", "edit"])["parameters"]!.AsObject();
        var outcome = await action.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", ["Desk.Agent"], "desk.agent", parameters,
            Files: [Picture("site plan.png", Png)]), default);
        Assert.Equal(stored, outcome.Ok);
        Assert.Equal(stored ? 1 : 0, images.Saved.Count);
        if (!stored) Assert.Equal(EditorImageAction.NotAllowed, outcome.FormError);   // neither right: refused before the picture is read
    }
}
