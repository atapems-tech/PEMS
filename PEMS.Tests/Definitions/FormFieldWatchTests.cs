using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-947 (R4): a field suggestion and a field check read a data source of this host whose placeholders are fields of the form; they are checked when the definition is loaded.</summary>
public sealed class FormFieldWatchTests
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static FieldDescriptor F(string name, FieldKind kind = FieldKind.Text) => new() { Name = name, Label = T(name, name), Kind = kind };

    private static readonly FieldSuggest ClassSuggest = new() { Source = "/d/technical-classes?q={value}", Fill = new Dictionary<string, string> { ["classCode"] = "code" }, LabelField = "title" };
    private static readonly FieldCheck DuplicateCheck = new()
    {
        Source = "/d/part-duplicates?mpn={value}&maker={maker}", Columns = ["code", "matchKind", "description"], ToneField = "matchKind",
        Tones = new Dictionary<string, string> { ["exact"] = "danger", ["similar"] = "warning" }, Found = T("{0} matches", "{0} مورد مشابه"), Empty = T("No duplicate.", "تکراری نیست.")
    };

    private static FormDefinition Form(params FieldDescriptor[] fields) => new()
    {
        Id = "pc-request-edit", Title = T("Part request", "درخواست کد کالا"), SubmitLabel = T("Save", "ذخیره"), Fields = fields
    };

    private static IEnumerable<string> PointersOf(FormDefinition form) => FormEngine.CheckDefinition(form).Select(e => e.Pointer);

    [Fact]
    public void A_suggestion_and_a_check_that_name_fields_of_the_form_are_a_valid_form()
        => Assert.Empty(FormEngine.CheckDefinition(Form(F("partName") with { Suggest = ClassSuggest }, F("classCode"), F("mpn") with { Check = DuplicateCheck }, F("maker"))));

    [Fact]
    public void A_check_may_preview_a_value_from_a_select_and_other_fields()
        => Assert.Empty(FormEngine.CheckDefinition(Form(F("formatKey", FieldKind.Select) with { Options = [new() { Value = "a", Label = T("A", "الف") }], Check = new() { Source = "/d/part-number-preview?key={value}&group={groupId}", Columns = ["preview"] } }, F("groupId"))));

    [Theory]
    [InlineData("https://evil.example/d/x?q={value}")]
    [InlineData("//evil.example/d/x")]
    [InlineData("/a/part-request-save?q={value}")]
    [InlineData("/d/technical-classes?q={nope}")]
    public void A_suggestion_reads_a_data_source_of_this_host_with_fields_of_the_form(string source)
        => Assert.Contains("/fields/0/suggest/source", PointersOf(Form(F("partName") with { Suggest = ClassSuggest with { Source = source } }, F("classCode"))));

    [Fact]
    public void A_suggestion_belongs_to_a_text_field_and_fills_other_fields_of_the_form()
    {
        Assert.Contains("/fields/0/suggest", PointersOf(Form(F("partName", FieldKind.Select) with { Suggest = ClassSuggest }, F("classCode"))));
        Assert.Contains("/fields/0/suggest/fill", PointersOf(Form(F("partName") with { Suggest = ClassSuggest }, F("other"))));
        Assert.Contains("/fields/0/suggest/fill", PointersOf(Form(F("partName") with { Suggest = ClassSuggest with { Fill = new Dictionary<string, string> { ["partName"] = "code" } } })));
        Assert.Empty(PointersOf(Form(F("partName") with { Suggest = ClassSuggest with { Fill = new Dictionary<string, string> { ["partName"] = "name", ["classCode"] = "code" } } }, F("classCode")))
            .Where(p => p.Contains("/suggest/fill")));   // a picked row writes the field itself too
        Assert.Contains("/fields/0/suggest/fill", PointersOf(Form(F("partName") with { Suggest = ClassSuggest with { Fill = new Dictionary<string, string>() } }, F("classCode"))));
        Assert.Contains("/fields/0/suggest/ambiguous", PointersOf(Form(F("partName") with { Suggest = ClassSuggest with { Ambiguous = TranslatableText.Of(("en", "{0} matches")) } }, F("classCode"))));
    }

    [Fact]
    public void A_suggestion_may_read_the_first_line_of_a_text_area_only_when_it_says_so()
    {
        // R4: the part request free text is the first line of the attributes text area
        var firstLine = ClassSuggest with { FirstLine = true };
        Assert.Empty(FormEngine.CheckDefinition(Form(F("attributes", FieldKind.TextArea) with { Suggest = firstLine }, F("classCode"))));
        Assert.Contains("/fields/0/suggest", PointersOf(Form(F("attributes", FieldKind.TextArea) with { Suggest = ClassSuggest }, F("classCode"))));
        Assert.Contains("/fields/0/suggest", PointersOf(Form(F("attributes", FieldKind.TextArea) with { Suggest = firstLine, ItemRows = new() { Columns = [new() { Key = "name", Label = T("Name", "نام") }] } }, F("classCode"))));
        Assert.Empty(FormEngine.CheckDefinition(Form(F("partName") with { Suggest = firstLine }, F("classCode"))));   // a text field has one line anyway
    }

    [Fact]
    public void A_check_names_values_of_its_items_and_known_tones()
    {
        Assert.Contains("/fields/0/check", PointersOf(Form(F("mpn", FieldKind.TextArea) with { Check = DuplicateCheck }, F("maker"))));
        Assert.Contains("/fields/0/check/source", PointersOf(Form(F("mpn") with { Check = DuplicateCheck })));   // {maker} is not a field
        Assert.Contains("/fields/0/check/tones", PointersOf(Form(F("mpn") with { Check = DuplicateCheck with { Tones = new Dictionary<string, string> { ["exact"] = "red" } } }, F("maker"))));
        Assert.Contains("/fields/0/check/tones", PointersOf(Form(F("mpn") with { Check = DuplicateCheck with { ToneField = null } }, F("maker"))));
        Assert.Contains("/fields/0/check/columns/0", PointersOf(Form(F("mpn") with { Check = DuplicateCheck with { Columns = ["code;drop"] } }, F("maker"))));
    }
}
