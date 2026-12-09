using System.Text.Json;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1247: a text left out of a definition takes the engine's standard text for that place; a text given in the definition still wins.</summary>
public sealed class DefaultTextsTests
{
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PemsJson.Options)!;

    [Fact]
    public void A_grid_column_without_a_header_takes_the_standard_one()
    {
        Assert.Equal(DefaultTexts.ActionsColumn, Read<GridColumn>("""{"key":"_actions","type":"actions"}""").Header);
        Assert.Equal("Status", Read<GridColumn>("""{"key":"status"}""").Header.Texts["en"]);
        Assert.Equal("assetNumber", Read<GridColumn>("""{"key":"assetNumber"}""").Header.Texts[TranslatableText.NeutralKey]);
        Assert.Equal("State", Read<GridColumn>("""{"key":"status","header":{"en":"State","fa":"وضعیت"}}""").Header.Texts["en"]);
    }

    [Fact]
    public void A_row_action_without_a_label_takes_the_standard_one_and_a_form_saves()
    {
        Assert.Equal("ویرایش", Read<GridRowAction>("""{"key":"edit","url":"/f/x/{id}"}""").Label.Texts["fa"]);
        Assert.Equal("Rename", Read<GridRowAction>("""{"key":"edit","label":{"en":"Rename","fa":"تغییر نام"},"url":"/f/x/{id}"}""").Label.Texts["en"]);
        Assert.Equal(DefaultTexts.Save, Read<FormDefinition>("""{"id":"x","title":{"en":"X","fa":"ایکس"},"fields":[]}""").SubmitLabel);
    }

    [Fact]
    public void The_default_is_written_out_so_the_browser_sees_the_same_text()
    {
        var json = JsonSerializer.Serialize(Read<GridColumn>("""{"key":"_actions","type":"actions"}"""), PemsJson.Options);
        Assert.Contains("عملیات", json);
    }
}
