using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1445: the common frame of the handlers and providers: the key, any signed-in user by default, and a parameter the catalog does not declare refused before the values are checked.</summary>
public sealed class DefinitionHandlerTests
{
    private sealed class Plain() : DefinitionHandler("plain");

    private sealed class WithInputs() : DefinitionHandler("notification.mark", CatalogInputs.Of("action:notification.mark"))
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
    public void An_undeclared_parameter_is_refused_before_the_own_check()
    {
        var errors = new WithInputs().ValidateParameters(new JsonObject { ["bogus"] = 1 });
        Assert.Equal(new[] { "/bogus", "/value" }, errors.Select(e => e.Pointer));
        Assert.Equal("'bogus' is not a parameter of notification.mark.", errors[0].Message);
        Assert.Equal("own", Assert.Single(new WithInputs().ValidateParameters(null)).Code);
    }
}
