using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Validation;
using PEMS.UI.Abstractions;
using static PEMS.Application.Definitions.EngineWords;

namespace PEMS.Tests.Definitions;

/// <summary>The engine texts below the web layer: by key, in both languages, with their values in place.</summary>
public class EngineWordsTests
{
    [Fact]
    public void A_text_comes_in_both_languages_with_its_values()
    {
        var (en, fa) = InBoth("form.unreadField", "m.x", "note");
        Assert.Contains("'m.x'", en);
        Assert.Contains("'note'", en);
        Assert.Contains("«note»", fa);
        Assert.Equal(fa, Say(true, "form.unreadField", "m.x", "note"));
    }

    [Fact]
    public void The_words_of_a_list_have_the_comma_of_each_language()
    {
        var (en, fa) = InBoth("page.unknownRegion", "l", "r", Joined(["a", "b"]));
        Assert.Contains("a, b", en);
        Assert.Contains("a، b", fa);
    }

    [Theory]
    [InlineData("Reject")]
    [InlineData("Cancel")]
    [InlineData("Hold")]
    [InlineData("Return")]
    public void An_action_that_needs_a_reason_has_its_text(string action)
    {
        Assert.False(string.IsNullOrWhiteSpace(WorkflowActionRules.ValidateAction(action, " ")));
        Assert.Null(WorkflowActionRules.ValidateAction(action, "because"));
    }

    [Fact]
    public void A_refused_slug_says_why_in_both_languages()
    {
        foreach (var problem in Enum.GetValues<SlugProblem>().Where(p => p != SlugProblem.None))
        {
            var (fa, en) = new SlugCheck("a", false, null, problem).Message;
            Assert.False(string.IsNullOrWhiteSpace(fa) || string.IsNullOrWhiteSpace(en), problem.ToString());
        }
    }

    [Theory]
    [InlineData('۳', '3')]
    [InlineData('٣', '3')]
    [InlineData('x', 'x')]
    public void A_digit_of_any_script_is_read_as_the_latin_one(char given, char expected) => Assert.Equal(expected, FieldValidator.Digit(given));
}
