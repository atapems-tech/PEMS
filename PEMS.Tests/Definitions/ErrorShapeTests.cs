using PEMS.UI.Abstractions;
using PEMS.Web.Api;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-380: the field errors a refused action gives a client.</summary>
public sealed class ErrorShapeTests
{
    [Fact]
    public void A_refused_action_has_a_pointer_a_stable_code_a_key_and_the_text_in_the_users_language()
    {
        var outcome = ActionOutcome.Refused("name", TranslatableText.Of(("en", "Too long."), ("fa", "بیش از حد طولانی است.")));
        var error = Assert.Single(ErrorShape.FromOutcome(outcome, "fa"));
        Assert.Equal(("/name", "refused", "Err_Refused", "بیش از حد طولانی است."), (error.Pointer, error.Code, error.MessageKey, error.Message));

        var form = Assert.Single(ErrorShape.FromOutcome(ActionOutcome.Refused(TranslatableText.Of(("en", "Not allowed."), ("fa", "مجاز نیست."))), "en"));
        Assert.Equal(("", "Not allowed."), (form.Pointer, form.Message));
    }
}
