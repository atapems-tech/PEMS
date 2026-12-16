using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-845: form links (view the original, switch the mode of a form) take the current values, hide by their condition or a missing value, and must be local; a searched multiSelect may name optionsFrom for its labels; ordered belongs to a multiSelect with options.</summary>
public sealed class FormLinksTests
{
    private static readonly FormRequestContext Ctx = new("en", "demo", ["Admin"], "hamid");
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static FieldDescriptor F(string name, FieldKind kind = FieldKind.Text) => new() { Name = name, Label = T(name, name), Kind = kind };

    private static FormDefinition Form(IReadOnlyList<FormLink> links, params FieldDescriptor[] fields) => new()
    {
        Id = "demo", Title = T("Demo", "نمونه"), SubmitLabel = T("Save", "ذخیره"), Fields = fields, Links = links
    };

    private static readonly FormLink Original = new() { Label = T("Original", "اصلی"), Href = "/p/letter-details?id={parentId}" };
    private static readonly FormLink Switch = new() { Label = T("Switch", "تبدیل"), Href = "/f/compose?referTo={parentId}", Visible = "values.referral != 'true'" };

    [Fact]
    public void A_link_takes_the_values_and_hides_by_its_condition_or_a_missing_value()
    {
        var form = Form([Original, Switch], F("parentId"), F("referral"));

        var reply = FormEngine.WithLinks(form, new Dictionary<string, string?> { ["parentId"] = "9002", ["referral"] = "false" }, Ctx);
        Assert.Equal(["/p/letter-details?id=9002", "/f/compose?referTo=9002"], reply.Links!.Select(l => l.Href));

        var referral = FormEngine.WithLinks(form, new Dictionary<string, string?> { ["parentId"] = "9002", ["referral"] = "true" }, Ctx);
        Assert.Equal(["/p/letter-details?id=9002"], referral.Links!.Select(l => l.Href));

        var fresh = FormEngine.WithLinks(form, new Dictionary<string, string?> { ["parentId"] = null, ["referral"] = "false" }, Ctx);
        Assert.Empty(fresh.Links!);
    }

    [Fact]
    public void A_value_is_encoded_into_the_address()
        => Assert.Equal("/p/letter-details?id=a%26b%3Dc", FormEngine.WithLinks(Form([Original], F("parentId")), new Dictionary<string, string?> { ["parentId"] = "a&b=c" }, Ctx).Links![0].Href);

    [Theory]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("/p/x?id={nope}")]
    public void A_link_must_be_local_and_name_fields_of_the_form(string href)
        => Assert.NotEmpty(FormEngine.CheckDefinition(Form([Original with { Href = href }], F("parentId"))).Where(e => e.Pointer.StartsWith("/links/0/href", StringComparison.Ordinal)));

    [Fact]
    public void A_searched_multiSelect_may_name_optionsFrom_but_a_searched_select_may_not()
    {
        var multi = F("to", FieldKind.MultiSelect) with { SearchSource = "Employee", OptionsFrom = "employees" };
        var single = F("to", FieldKind.Select) with { SearchSource = "Employee", OptionsFrom = "employees" };
        Assert.DoesNotContain(FormEngine.CheckDefinition(Form([], multi)), e => e.Pointer == "/fields/0/searchSource");
        Assert.Contains(FormEngine.CheckDefinition(Form([], single)), e => e.Pointer == "/fields/0/searchSource");
    }

    [Fact]
    public void AutoSave_names_a_submit_action_a_field_and_a_sane_interval()
    {
        var draft = new FormSubmitAction { Key = "draft", Label = T("Draft", "پیش‌نویس"), ActionKey = "save" };
        var auto = new FormAutoSave { Submit = "draft", Flag = "auto", Saved = T("Saved {0}", "ذخیره {0}"), Failed = T("Not saved", "ذخیره نشد") };
        var ok = Form([], F("auto")) with { SubmitActions = [draft], AutoSave = auto };
        Assert.Empty(FormEngine.CheckDefinition(ok).Where(e => e.Pointer.StartsWith("/autoSave", StringComparison.Ordinal)));
        var wrong = ok with { SubmitActions = [], AutoSave = auto with { Seconds = 5, Flag = "nope" } };
        var pointers = FormEngine.CheckDefinition(wrong).Select(e => e.Pointer).ToList();
        Assert.Contains("/autoSave/submit", pointers);
        Assert.Contains("/autoSave/seconds", pointers);
        Assert.Contains("/autoSave/flag", pointers);
    }

    [Fact]
    public void Ordered_belongs_to_a_multiSelect_with_options()
    {
        var ok = F("chain", FieldKind.MultiSelect) with { Ordered = true, OptionsFrom = "approvers" };
        var wrong = F("chain", FieldKind.Select) with { Ordered = true, OptionsFrom = "approvers" };
        Assert.DoesNotContain(FormEngine.CheckDefinition(Form([], ok)), e => e.Pointer == "/fields/0/ordered");
        Assert.Contains(FormEngine.CheckDefinition(Form([], wrong)), e => e.Pointer == "/fields/0/ordered");
    }
}
