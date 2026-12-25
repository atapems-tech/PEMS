using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>The Bootstrap skin of the alert writes the element, the tone and the extra classes the pages wrote by hand.</summary>
public sealed class AlertComponentTests
{
    [Theory]
    [InlineData(AlertTone.Danger, "py-2 px-3 small", "alert alert-danger py-2 px-3 small", "alert")]
    [InlineData(AlertTone.Success, "py-2 px-3 small", "alert alert-success py-2 px-3 small", "status")]
    [InlineData(AlertTone.Warning, null, "alert alert-warning", "alert")]
    [InlineData(AlertTone.Info, "small mb-0", "alert alert-info small mb-0", "status")]
    [InlineData(AlertTone.Light, "border small", "alert alert-light border small", "status")]
    [InlineData(AlertTone.None, "border small", "alert border small", "status")]
    public void Writes_the_alert_element_with_the_tone_and_the_extra_classes_the_page_gave(AlertTone tone, string? css, string expectedClass, string role)
        => Assert.Equal($"<div class=\"{expectedClass}\" role=\"{role}\"><span>Saved</span></div>",
            UiTestRenderer.Html<PemsAlert>(new AlertOptions { Tone = tone, Css = css, Message = "Saved" }));

    [Fact]
    public void A_trace_id_shows_as_code_for_support()
        => Assert.Contains("<code dir=\"ltr\">00-abc</code>", UiTestRenderer.Html<PemsAlert>(new AlertOptions { Tone = AlertTone.Danger, Message = "Failed", TraceId = "00-abc" }));

    [Fact]
    public void Other_attributes_stay_on_the_element_and_the_page_role_wins()
    {
        var html = UiTestRenderer.Html<PemsAlert>(new AlertOptions
        {
            Css = "small", Message = "x", Attributes = new Dictionary<string, object> { ["id"] = "pemsOpcWarnings", ["role"] = "note", ["hidden"] = "hidden" }
        });
        Assert.StartsWith("<div class=\"alert alert-info small\"", html);
        Assert.Contains("id=\"pemsOpcWarnings\"", html);
        Assert.Contains("hidden=\"hidden\"", html);
        Assert.Contains("role=\"note\"", html);
        Assert.DoesNotContain("role=\"status\"", html);   // the page role replaces the default
    }
}
