using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1218: the generic field inputs the account and break-glass forms need (autofill hint, focus, direction, spelling check, rows) are written only when set.</summary>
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
}
