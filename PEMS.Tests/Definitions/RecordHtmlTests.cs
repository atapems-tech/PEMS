using PEMS.Persistence.Services;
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
}
