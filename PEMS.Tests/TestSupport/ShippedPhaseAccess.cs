using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1250 (ERP round 1): the phase access of a shipped model over a test database (the status and the stage are read from it, nothing is mocked).</summary>
public static class ShippedPhaseAccess
{
    public const string WorkOrder = "work.work-order";

    /// <summary>The published models the service reads: the shipped work order.</summary>
    public static IDefinitionStore Store() => new StubDefinitionStore(new PublishedDefinition("model", WorkOrder, "core", 1, Payload().ToJsonString(), "shipped", """{ "en": "Work order", "fa": "دستور کار" }"""));

    /// <summary>The flat payload of the shipped work order model.</summary>
    public static JsonObject Payload() => ShippedDefinitions.Payload("model", WorkOrder);

    /// <summary>The parsed phase access of the shipped work order model.</summary>
    public static RecordPhaseAccess Definition() => RecordPhaseAccess.Parse(Payload()[RecordPhaseAccess.Property]) ?? throw new InvalidOperationException("The shipped work order has no phase access.");

    /// <summary>The service over a test database; <paramref name="positions"/> says where a record stands in its flow (<see cref="InMemoryFlowBook"/>), without it the stored status decides.</summary>
    public static IRecordPhaseAccess Over(PEMSDbContext db, IAccessControlService access, IRecordFlowPosition? positions = null)
        => new RecordPhaseAccessService(db, access, new RecordTypeRegistry(Store()), EntityCatalog.Default(), positions);
}
