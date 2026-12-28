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
    public void The_words_and_the_limits_of_a_value_are_the_catalogs()
    {
        static string[] Told(string key, string given) => CatalogCheck.With([], key, JsonNode.Parse(given)!.AsObject()).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Told("source:code-image", """{ "format": "png" }""").Where(e => e.StartsWith("/format", StringComparison.Ordinal)));
        Assert.Contains("/format wrong-type", Told("source:code-image", """{ "format": "bmp" }"""));
        Assert.Contains("/maxRows range", Told("action:record.import", """{ "maxRows": 0 }"""));
        Assert.Contains("/maxRows range", Told("action:record.import", """{ "maxRows": 100001 }"""));
        Assert.Contains("/sources/0/allRows wrong-type", Told("source:record-code-match", """{ "sources": [ { "allRows": "yes" } ] }"""));
    }

    [Fact]
    public void A_part_without_parameters_refuses_every_one()
        => Assert.Equal(["/anything"], CatalogCheck.With([], "source:flow-tasks", new JsonObject { ["anything"] = 1 }).Select(e => e.Pointer));

    [Fact]
    public void A_part_the_catalog_does_not_know_is_left_to_itself()
        => Assert.Empty(CatalogCheck.With([], "action:no.such-part", new JsonObject { ["anything"] = 1 }));
}
