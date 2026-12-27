using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The catalog says which parameters a part takes; the check follows it without a list of its own.</summary>
public class CatalogCheckTests
{
    private static List<(string At, string Code)> Problems(string parameters, params DefinitionFieldError[] own)
        => CatalogCheck.With(own, "action:view.move", JsonNode.Parse(parameters)!.AsObject()).Select(e => (e.Pointer, e.Code)).ToList();

    [Fact]
    public void Declared_parameters_of_the_right_type_pass()
        => Assert.Empty(Problems("""{ "recordType": "desk.ticket", "mode": "day", "start": "from", "end": "to" }"""));

    [Fact]
    public void An_undeclared_name_and_a_wrong_type_are_told_at_their_place()
        => Assert.Equal([("/mode", "wrong-type"), ("/colour", "unknown-property")], Problems("""{ "recordType": "desk.ticket", "mode": 3, "colour": "red" }"""));

    [Fact]
    public void What_the_part_says_itself_is_not_told_twice()
        => Assert.Equal([("/mode", "own")], Problems("""{ "recordType": "desk.ticket", "mode": 3 }""", new DefinitionFieldError("/mode", "own", "Def_Err_Type", "own words")));

    [Fact]
    public void A_part_the_catalog_does_not_know_is_left_to_itself()
        => Assert.Empty(CatalogCheck.With([], "action:no.such-part", new JsonObject { ["anything"] = 1 }));
}
