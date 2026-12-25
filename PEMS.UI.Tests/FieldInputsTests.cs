using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1218 and SCRUM-1013: the generic field inputs the account, break-glass and sign-in forms need are written only when set.</summary>
public class FieldInputsTests
{
    private static async Task<string> Render(FieldDescriptor descriptor)
    {
        await using var provider = new ServiceCollection().AddPemsUi().BuildServiceProvider();
        var renderer = provider.CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();
        return await renderer.RenderAsync<PemsField>(new Dictionary<string, object?> { [nameof(PemsField.Descriptor)] = descriptor });
    }

    private static FieldDescriptor Field(FieldKind kind) => new() { Name = "code", Label = TranslatableText.Literal("Code"), Kind = kind };

    [Fact]
    public async Task A_text_field_writes_the_inputs_it_is_given()
    {
        var html = await Render(Field(FieldKind.Text) with { AutoComplete = "one-time-code", AutoFocus = true, Dir = "ltr", SpellCheck = false });
        Assert.Contains("autocomplete=\"one-time-code\"", html);
        Assert.Contains("autofocus", html);
        Assert.Contains("dir=\"ltr\"", html);
        Assert.Contains("spellcheck=\"false\"", html);
    }

    [Fact]
    public async Task A_field_without_the_inputs_renders_as_before()
    {
        var html = await Render(Field(FieldKind.Text));
        Assert.DoesNotContain("autocomplete", html);
        Assert.DoesNotContain("autofocus", html);
        Assert.DoesNotContain("dir=", html);
        Assert.DoesNotContain("spellcheck", html);
    }

    [Fact]
    public async Task A_text_field_with_options_suggests_them_and_one_without_has_no_list()
    {
        var html = await Render(Field(FieldKind.Text) with { Options = [new() { Value = "code", Label = TranslatableText.Literal("Code of it") }] });
        Assert.Contains("<datalist", html);
        Assert.Contains("value=\"code\"", html);
        Assert.Matches("list=\"[^\"]+-list\"", html);
        Assert.DoesNotContain("list", await Render(Field(FieldKind.Text)));
    }

    [Fact]
    public async Task A_password_keeps_new_password_unless_the_view_says_otherwise()
    {
        Assert.Contains("autocomplete=\"new-password\"", await Render(Field(FieldKind.Password)));
        Assert.Contains("autocomplete=\"current-password\"", await Render(Field(FieldKind.Password) with { AutoComplete = "current-password" }));
    }

    [Fact]
    public async Task A_text_area_takes_rows_direction_and_spelling()
    {
        var html = await Render(Field(FieldKind.TextArea) with { Rows = 4, Dir = "ltr", SpellCheck = false });
        Assert.Contains("rows=\"4\"", html);
        Assert.Contains("dir=\"ltr\"", html);
        Assert.Contains("spellcheck=\"false\"", html);
    }

    // SCRUM-1013: the sign-in page's field look (icon, show/hide button, label for screen readers only) as generic inputs
    [Fact]
    public async Task An_icon_and_a_show_hide_button_sit_inside_the_input()
    {
        var html = await Render(Field(FieldKind.Password) with { Icon = "bi-lock", Reveal = true });
        Assert.Contains("class=\"pems-field__control pems-field__control--icon pems-field__control--reveal\"", html);
        Assert.Contains("class=\"bi bi-lock pems-field__icon\"", html);
        Assert.Contains("data-pems-reveal=\"f-code\"", html);
        Assert.Contains("aria-pressed=\"false\"", html);
        Assert.True(html.IndexOf("<input", StringComparison.Ordinal) < html.IndexOf("pems-field__icon", StringComparison.Ordinal), "the icon follows the input");
    }

    [Fact]
    public async Task The_show_hide_button_is_only_for_a_password()
    {
        var html = await Render(Field(FieldKind.Text) with { Reveal = true });
        Assert.DoesNotContain("data-pems-reveal", html);
        Assert.DoesNotContain("pems-field__control", html);
    }

    [Fact]
    public async Task A_field_without_icon_or_button_has_no_wrapper_and_a_visible_label()
    {
        var html = await Render(Field(FieldKind.Text));
        Assert.DoesNotContain("pems-field__control", html);
        Assert.DoesNotContain("visually-hidden", html);
        Assert.Contains("class=\"pems-field__label\"", html);
    }

    [Fact]
    public async Task A_hidden_label_stays_for_screen_readers()
    {
        var html = await Render(Field(FieldKind.Text) with { LabelHidden = true });
        Assert.Contains("class=\"pems-field__label visually-hidden\" for=\"f-code\"", html);
        Assert.Contains("Code", html);
    }
}
