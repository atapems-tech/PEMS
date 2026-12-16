using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-995 (TB-10): a form's side panel is checked when the definition is loaded, and "save and next" opens the empty form with the kept values.</summary>
public sealed class FormPanelsTests
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static FieldDescriptor F(string name, FieldKind kind = FieldKind.Text) => new() { Name = name, Label = T(name, name), Kind = kind };

    private static readonly FormPanel Files = new() { Key = "files", Title = T("Documents", "اسناد"), Kind = "files", Field = "scan", Empty = T("No file yet.", "هنوز پرونده‌ای نیست.") };
    private static readonly FormPanel Thread = new()
    {
        Key = "thread", Title = T("Thread", "رشته"), Kind = "rows", Field = "senderId", Source = "/d/party-letters?pageSize=20&f.partyId=eq:{value}",
        LabelField = "subject", SubField = "number", Href = "/p/letter-details?id={id}", Empty = T("No letters.", "نامه‌ای نیست.")
    };

    private static readonly FormSubmitAction RegisterNext = new() { Key = "next", Label = T("Register and next", "ثبت و بعدی"), ActionKey = "letter-register", Next = true, Keep = ["senderId"] };

    private static FormDefinition Form(params FieldDescriptor[] fields) => new()
    {
        Id = "register", Title = T("Register", "ثبت"), SubmitLabel = T("Register", "ثبت"), Fields = fields
    };

    private static IEnumerable<string> PointersOf(FormDefinition form) => FormEngine.CheckDefinition(form).Select(e => e.Pointer);

    [Fact]
    public void A_files_panel_and_a_rows_panel_with_save_and_next_are_a_valid_form()
        => Assert.Empty(FormEngine.CheckDefinition(Form(F("scan", FieldKind.File), F("senderId"), F("subject")) with { Panels = [Files, Thread], SubmitActions = [RegisterNext] }));

    [Fact]
    public void The_panels_go_into_a_region_of_the_layout_only()
    {
        var form = Form(F("scan", FieldKind.File), F("senderId")) with
        {
            Panels = [Files],
            Layout = new() { Regions = [new() { Key = "main", Span = 8 }, new() { Key = "side", Span = 4 }] },
            Sections = [new() { Key = "main", Title = T("Main", "اصلی"), Region = "main", Fields = ["scan", "senderId"] }]
        };
        Assert.DoesNotContain("/panelsRegion", PointersOf(form with { PanelsRegion = "side" }));
        Assert.Contains("/panelsRegion", PointersOf(form with { PanelsRegion = "nope" }));
        Assert.Contains("/panelsRegion", PointersOf(Form(F("scan", FieldKind.File)) with { PanelsRegion = "side" }));
    }

    [Theory]
    [InlineData("https://evil.example/d/x")]
    [InlineData("//evil.example/d/x")]
    [InlineData("/a/letter-register")]
    [InlineData("/d/party-letters?f.partyId=eq:{value}\"><script>")]
    public void A_rows_panel_reads_a_data_source_of_this_host(string source)
        => Assert.Contains("/panels/0/source", PointersOf(Form(F("senderId")) with { Panels = [Thread with { Source = source }] }));

    [Fact]
    public void A_panel_names_a_field_of_the_form_of_the_right_kind()
    {
        Assert.Contains("/panels/0/field", PointersOf(Form(F("senderId")) with { Panels = [Files] }));
        Assert.Contains("/panels/0/field", PointersOf(Form(F("scan")) with { Panels = [Files] }));   // a files panel needs a file field
        Assert.Contains("/panels/0/kind", PointersOf(Form(F("senderId")) with { Panels = [Thread with { Kind = "chart" }] }));
        Assert.Contains("/panels/0/source", PointersOf(Form(F("scan", FieldKind.File)) with { Panels = [Files with { Source = "/d/x" }] }));
        Assert.Contains("/panels/1/key", PointersOf(Form(F("senderId")) with { Panels = [Thread, Thread] }));
        Assert.Contains("/panels/0/href", PointersOf(Form(F("senderId")) with { Panels = [Thread with { Href = "javascript:alert(1)" }] }));
        Assert.Contains("/panels/0/labelField", PointersOf(Form(F("senderId")) with { Panels = [Thread with { LabelField = null }] }));
    }

    [Fact]
    public void Kept_fields_belong_to_a_next_action_and_name_fields_that_are_not_files()
    {
        Assert.Contains("/submitActions/0/keep", PointersOf(Form(F("senderId")) with { SubmitActions = [RegisterNext with { Next = false }] }));
        Assert.Contains("/submitActions/0/keep", PointersOf(Form(F("other")) with { SubmitActions = [RegisterNext] }));
        Assert.Contains("/submitActions/0/keep", PointersOf(Form(F("senderId", FieldKind.File)) with { SubmitActions = [RegisterNext] }));
    }

    [Fact]
    public void Save_and_next_opens_the_empty_form_with_the_query_and_the_kept_values()
    {
        var query = new KeyValuePair<string, string?>[] { new("projectId", "3"), new("senderId", "old") };
        var values = new Dictionary<string, string?> { ["senderId"] = "42", ["subject"] = "Kick-off & scope" };
        Assert.Equal("/f/letter-register?projectId=3&senderId=42", FormEngine.NextAddress("letter-register", query, RegisterNext, values));
        Assert.Equal("/f/letter-register?projectId=3", FormEngine.NextAddress("letter-register", query, RegisterNext, new Dictionary<string, string?> { ["senderId"] = "" }));
        Assert.Equal("/f/letter-register?projectId=3&senderId=old", FormEngine.NextAddress("letter-register", query, RegisterNext with { Keep = null }, values));
        Assert.Equal("/f/letter-register?senderId=a%26b", FormEngine.NextAddress("letter-register", [], RegisterNext, new Dictionary<string, string?> { ["senderId"] = "a&b" }));
    }
}
