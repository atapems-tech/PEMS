using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>The shipped models as they stand after a start: parsed, and an adopted one bound to the columns of its table.</summary>
public static class ShippedModels
{
    public static RecordType Bound(string key)
    {
        using var db = PemsDbContextFactory.CreateInMemory("shipped-models-" + Guid.NewGuid());
        var parts = key.Split('.');
        var type = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", key));
        RecordWhere.UseModel(db.Model);
        if (type.Adopt is not null) Assert.Empty(ModelAdoptions.Register(type, EntityCatalog.Default(), db.Model));
        return type;
    }
}
