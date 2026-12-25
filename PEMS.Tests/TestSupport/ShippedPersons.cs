using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1415: the shipped models that are a source of persons, over the rows a test hands them.</summary>
public static class ShippedPersons
{
    public const string Commodity = "part-catalogue.commodity-responsible", CommodityGroup = "part-catalogue.commodity-group", Pool = "part-catalogue.approver",
        MaintenanceGroup = "organization.maintenance-group", TeamMember = "organization.team-member";

    public static PersonSources Over(FakeRecordRows? rows = null)
        => new(new StubDefinitionStore(new[] { Commodity, Pool, MaintenanceGroup, TeamMember }
            .Select(key => new PublishedDefinition(SlugKinds.Model, key, "core", 1, ShippedDefinitions.Payload("model", key).ToJsonString(), key)).ToArray()), rows ?? new FakeRecordRows());
}
