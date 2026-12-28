using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1445: the common frame of the handlers and providers: the key, any signed-in user by default, and what the catalog says of a parameter after the handler's own check.</summary>
public sealed class DefinitionHandlerTests
{
    private sealed class Plain() : DefinitionHandler("plain");

    private sealed class WithInputs() : DefinitionHandler("flow-statuses")
    {
        protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors) => errors.Add(new("/value", "own", "Def_Err_Type", "own check"));
    }

    [Fact]
    public void A_handler_without_inputs_or_check_accepts_any_parameters_and_any_signed_in_user()
    {
        var handler = new Plain();
        Assert.Equal("plain", handler.Key);
        Assert.Null(handler.AllowedRoles);
        Assert.Empty(handler.ValidateParameters(null));
        Assert.Empty(handler.ValidateParameters(new JsonObject { ["anything"] = 1 }));
    }

    [Fact]
    public void What_the_handler_asks_comes_first_then_what_the_catalog_says()
    {
        var errors = new WithInputs().ValidateParameters(new JsonObject { ["bogus"] = 1, ["responsible"] = "yes" });
        Assert.Equal(new[] { ("/value", "own"), ("/bogus", "unknown-property"), ("/responsible", "wrong-type") }, errors.Select(e => (e.Pointer, e.Code)));
        Assert.Equal("own", Assert.Single(new WithInputs().ValidateParameters(null)).Code);
    }
}
