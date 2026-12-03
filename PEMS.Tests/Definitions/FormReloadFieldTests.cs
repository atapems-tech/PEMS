using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-845 (R2 F-g): a template picker reopens the form with its value in the address; it is a select, and the action never gets its value.</summary>
public sealed class FormReloadFieldTests
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static readonly FieldDescriptor Template = new()
    {
        Name = "templateId", Label = T("Template", "قالب"), Kind = FieldKind.Select, Reload = true,
        Options = [new() { Value = "7", Label = T("Request for information", "درخواست اطلاعات") }]
    };

    private static FormDefinition Form(params FieldDescriptor[] fields) => new()
    {
        Id = "letter-compose", Title = T("Compose", "نگارش"), SubmitLabel = T("Save", "ذخیره"), Fields = fields
    };

    private static readonly FieldDescriptor Subject = new() { Name = "subject", Label = T("Subject", "موضوع") };

    [Fact]
    public void A_template_picker_is_a_valid_select_and_its_value_is_not_handed_to_the_action()
    {
        var form = Form(Template, Subject);
        Assert.Empty(FormEngine.CheckDefinition(form));
        var values = FormEngine.ActionValues(form, new Dictionary<string, string?> { ["templateId"] = "7", ["subject"] = "RFI" });
        Assert.Equal(["subject"], values.Keys);
        Assert.Equal("RFI", values["subject"]);
    }

    [Fact]
    public void A_form_without_a_reload_field_hands_over_the_same_values()
    {
        var values = new Dictionary<string, string?> { ["subject"] = "RFI" };
        Assert.Same(values, FormEngine.ActionValues(Form(Subject), values));
    }

    [Fact]
    public void Reload_belongs_to_a_shown_select_without_dependsOn()
    {
        Assert.Contains(FormEngine.CheckDefinition(Form(Subject with { Reload = true })), e => e.Pointer == "/fields/0/reload");
        Assert.Contains(FormEngine.CheckDefinition(Form(Template with { Hidden = true })), e => e.Pointer == "/fields/0/reload");
    }
}
