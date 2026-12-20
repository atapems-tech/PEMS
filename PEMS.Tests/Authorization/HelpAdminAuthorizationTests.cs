using System.Text.Json.Nodes;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Authorization;

/// <summary>
/// SCRUM-1250 (wave 2, audit item 4): the Help administration (articles, visuals, standard references) is for SystemAdmin and EngineeringManager only, as the old HelpController and the Admin Help
/// operations were. A spec test over the shipped help definitions: the write and delete permissions of the models are granted to those two roles and no others, the models leave only reading to everyone,
/// every help- write action runs a record handler on a help model (so the model's permission decides), and a reader without the write permission sees published rows only.
/// </summary>
public class HelpAdminAuthorizationTests
{
    private static readonly string[] Models = ["help.article", "help.visual"];
    private static readonly string[] Roles = [SystemRoles.SystemAdmin, SystemRoles.EngineeringManager];

    [Fact]
    public void AdminHelp_OperationsRequireSystemAdminOrEngineeringManager_AndCoverArticlesVisualsAndStandards()
    {
        // the grants: write and delete of both models go to the two roles and to nobody else
        var grants = ((JsonArray)ShippedDefinitions.Payload("permission-set", "help-access")["grants"]!).OfType<JsonObject>().ToList();
        foreach (var model in Models)
        {
            var parts = model.Split('.');
            foreach (var verb in new[] { "write", "delete" })
            {
                var name = ModelRecords.Permission(parts[0], parts[1], verb);
                var grant = Assert.Single(grants, g => g["permission"]!.GetValue<string>() == name);
                Assert.Equal(Roles.OrderBy(x => x, StringComparer.Ordinal), ((JsonArray)grant["roles"]!).Select(r => r!.GetValue<string>()).OrderBy(x => x, StringComparer.Ordinal));
            }
            // the model leaves only reading to everyone, and no extra right opens create or edit
            var payload = ShippedDefinitions.Payload("model", model);
            Assert.Equal(["read"], ((JsonArray)payload["everyone"]!).Select(v => v!.GetValue<string>()).ToArray());
            Assert.Null(payload["rights"]);
            // a reader without the write permission sees published rows only; a row no rule lets through is not read
            var access = (JsonObject)payload["rowAccess"]!;
            Assert.Equal("none", access["default"]!.GetValue<string>());
            var rules = ((JsonArray)access["rules"]!).OfType<JsonObject>().ToList();
            Assert.Equal(2, rules.Count);
            Assert.Equal(ModelRecords.Permission(parts[0], parts[1], "write"), rules[0]["permission"]!.GetValue<string>());
            Assert.True(rules[1]["everyone"]!.GetValue<bool>());
            Assert.True(rules[1]["where"]!["is-published"]!.GetValue<bool>());
        }
        // every write action (articles, visuals and standard references) is a record write on a help model, with no gate that would open it
        var writes = 0;
        foreach (var shipped in ShippedDefinitions.All("action").Where(a => a.Key.StartsWith("help-", StringComparison.Ordinal) && a.Key != "help-ask"))
        {
            var action = ShippedDefinitions.Payload("action", shipped.Key);
            var handlers = action["handler"]?.GetValue<string>() == "action.steps"
                ? ((JsonArray)action["parameters"]!["steps"]!).OfType<JsonObject>().Select(x => (x["handler"]!.GetValue<string>(), x["parameters"]!.AsObject())).ToList()
                : [(action["handler"]!.GetValue<string>(), action["parameters"]!.AsObject())];
            foreach (var (handler, parameters) in handlers)
            {
                Assert.StartsWith("record.", handler);
                Assert.Contains(parameters["recordType"]!.GetValue<string>(), Models);
                Assert.Null(parameters["gate"]);
                writes++;
            }
        }
        Assert.True(writes >= 13, "the article, visual and standard reference actions were found");
    }
}
