using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-996 (R4, SCRUM-940): an item-rows textarea (the baseline MR item rows) is checked when the definition is loaded; the post stays the textarea's lines.</summary>
public sealed class FormItemRowsTests
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static readonly FieldItemColumn Part = new()
    {
        Key = "part", Label = T("Part", "قطعه"), Kind = "lookup", Source = "/d/mr-part-lookup?pageSize=20&q={q}", ValueField = "partNumber", LabelField = "description",
        Fill = new Dictionary<string, string> { ["description"] = "description", ["unit"] = "unit" }
    };

    private static readonly FieldItemRows Rows = new()
    {
        Columns = [new() { Key = "description", Label = T("Description", "شرح") }, Part, new() { Key = "qty", Label = T("Qty", "مقدار"), Kind = "number" }, new() { Key = "unit", Label = T("Unit", "واحد") }],
        NotCatalogued = T("Use {0} (not catalogued)", "استفاده از {0} (خارج از فهرست کالا)")
    };

    private static FormDefinition Form(FieldItemRows rows, FieldKind kind = FieldKind.TextArea) => new()
    {
        Id = "mr-create", Title = T("New MR", "درخواست جدید"), SubmitLabel = T("Save", "ذخیره"),
        Fields = [new() { Name = "items", Label = T("Items", "اقلام"), Kind = kind, ItemRows = rows }]
    };

    private static IEnumerable<string> PointersOf(FieldItemRows rows, FieldKind kind = FieldKind.TextArea) => FormEngine.CheckDefinition(Form(rows, kind)).Select(e => e.Pointer);

    [Fact]
    public void The_baseline_item_rows_are_a_valid_textarea_field()
        => Assert.Empty(FormEngine.CheckDefinition(Form(Rows)));

    [Fact]
    public void Item_rows_belong_to_a_textarea_with_one_to_eight_columns_of_known_kinds()
    {
        Assert.Contains("/fields/0/itemRows", PointersOf(Rows, FieldKind.Text));
        Assert.Contains("/fields/0/itemRows/columns", PointersOf(Rows with { Columns = [] }));
        Assert.Contains("/fields/0/itemRows/columns/0/kind", PointersOf(Rows with { Columns = [new() { Key = "a", Label = T("A", "الف"), Kind = "date" }] }));
        Assert.Contains("/fields/0/itemRows/columns/1/key", PointersOf(Rows with { Columns = [new() { Key = "a", Label = T("A", "الف") }, new() { Key = "a", Label = T("B", "ب") }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/key", PointersOf(Rows with { Columns = [new() { Key = "A b", Label = T("A", "الف") }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/source", PointersOf(Rows with { Columns = [new() { Key = "a", Label = T("A", "الف"), Source = "/d/x?q={q}" }] }));   // a text column reads nothing
    }

    [Theory]
    [InlineData("https://evil.example/d/x?q={q}")]
    [InlineData("//evil.example/d/x?q={q}")]
    [InlineData("/d/mr-part-lookup?pageSize=20")]
    [InlineData("/a/mr-create?q={q}")]
    public void A_lookup_column_reads_a_data_source_of_this_host_with_the_typed_text(string source)
        => Assert.Contains("/fields/0/itemRows/columns/1/source", PointersOf(Rows with { Columns = [Rows.Columns[0], Part with { Source = source }, Rows.Columns[2], Rows.Columns[3]] }));

    [Fact]
    public void Fill_maps_other_columns_to_values_of_the_item()
    {
        Assert.Contains("/fields/0/itemRows/columns/1/fill", PointersOf(Rows with { Columns = [Rows.Columns[0], Part with { Fill = new Dictionary<string, string> { ["nope"] = "unit" } }] }));
        Assert.Contains("/fields/0/itemRows/columns/1/fill", PointersOf(Rows with { Columns = [Rows.Columns[0], Part with { Fill = new Dictionary<string, string> { ["part"] = "unit" } }] }));
        Assert.Contains("/fields/0/itemRows/columns/1/valueField", PointersOf(Rows with { Columns = [Rows.Columns[0], Part with { ValueField = null }] }));
    }

    [Fact]
    public void A_select_column_has_its_options_or_a_source_and_no_other_column_has_options()   // SCRUM-1419
    {
        FieldItemColumn select = new() { Key = "field", Label = T("Field", "فیلد"), Kind = "select" };
        FieldItemColumn read = select with { Source = "/d/fields?f.ref=eq:{ref}", ValueField = "value", LabelField = "label" };
        IReadOnlyList<FieldOption> options = [new() { Value = "is", Label = T("is", "برابر است با") }];
        Assert.Empty(PointersOf(Rows with { Columns = [read, select with { Key = "operator", Options = options }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/options", PointersOf(Rows with { Columns = [select] }));
        Assert.Contains("/fields/0/itemRows/columns/0/options", PointersOf(Rows with { Columns = [read with { Options = options }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/options", PointersOf(Rows with { Columns = [new() { Key = "a", Label = T("A", "الف"), Options = options }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/source", PointersOf(Rows with { Columns = [read with { Source = "https://elsewhere.example/d/x" }] }));
        Assert.Contains("/fields/0/itemRows/columns/0/valueField", PointersOf(Rows with { Columns = [read with { ValueField = null }] }));
    }
}
