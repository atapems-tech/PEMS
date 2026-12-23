using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-428: an MR item's part number is resolved on the server against the registered parts (completed part catalogue requests,
/// then Material Master). A registered part is linked and fills an empty description and unit; a typed part number that is not
/// registered stays free text ("not catalogued"). SCRUM-1250: the registered parts are read from the data source pc-registered-part.
/// </summary>
public class MrRegisteredPartTests
{
    private static async Task<(PEMSDbContext Db, MaterialRequisitionService Mr)> EnvAsync(string name)
    {
        var db = PemsDbContextFactory.CreateInMemory("mr428_" + name);
        db.Projects.Add(new Project { ProjectId = 1, ProjectCode = "TP", ProjectName = "Test Project", IsActive = true });
        db.Disciplines.Add(new Discipline { DisciplineId = 1, Code = "MECH", Name = "Mechanical", IsActive = true });
        var each = new MaterialUOM { Code = "EA", Name = "Each" };
        var set = new MaterialUOM { Code = "SET", Name = "Set" };
        db.AddRange(each, set);
        await db.SaveChangesAsync();

        var request = new PartCatalogueRequest
        {
            RequesterEmployeeId = 1, Status = "Completed", AssignedPartNumber = "PCR-ABC-001", UnitOfMeasureId = set.MaterialUOMId,
            ManufacturerPartNumber = "6ES7-214", NewManufacturerName = "Siemens", IsNewManufacturer = true, CompletedDate = DateTime.Now
        };
        request.Attributes.Add(new PartCatalogueRequestAttribute { Name = PartCatalogueRequestAttribute.FreeFormatText, Value = "PLC CPU 1214C" });
        db.PartCatalogueRequests.Add(request);
        // a draft with the same number never counts as registered
        db.PartCatalogueRequests.Add(new PartCatalogueRequest { RequesterEmployeeId = 1, Status = "Draft", AssignedPartNumber = "DRAFT-1" });
        db.MaterialItems.Add(new MaterialItem { MaterialCode = "MAT-9", Description = "Gasket 2in", UomId = each.MaterialUOMId, IsActive = true });
        await db.SaveChangesAsync();
        var material = await db.MaterialItems.SingleAsync(m => m.MaterialCode == "MAT-9");
        // the registered parts as the data source pc-registered-part answers them (the matching itself is the generic record-code-match, tested with its definitions)
        var parts = new Parts(new RegisteredPart("CatalogueRequest", request.PartCatalogueRequestId, "PCR-ABC-001", "PLC CPU 1214C", "SET"), new RegisteredPart("MaterialItem", material.MaterialItemId, "MAT-9", "Gasket 2in", "EA"));
        return (db, new MaterialRequisitionService(db, reads: parts));
    }

    [Fact]
    public async Task Registered_parts_are_linked_and_fill_an_empty_description_and_unit_typed_ones_stay_free_text()
    {
        var (db, mr) = await EnvAsync(nameof(Registered_parts_are_linked_and_fill_an_empty_description_and_unit_typed_ones_stay_free_text));

        var (ok, error, id) = await mr.CreateAsync("MR-428-1", 1, 1, null, "test", null, null, null, new()
        {
            ("", " pcr abc/001 ", 2, null),              // catalogue part, other spelling, no description: all from the part
            ("Own text", "mat9", 5, "PCS"),             // Material Master part: link, but the typed description and unit stay
            ("Valve 3in", "VLV-NEW-77", 1, "EA"),       // typed, not registered: free text
            ("", "DRAFT-1", 1, null),                   // a draft is not registered and there is no description: row skipped
            ("Bolt", null, 10, "EA"),                   // no part number at all
        });
        Assert.True(ok, error);

        var items = await db.MaterialRequisitionItems.Where(i => i.MRId == id).OrderBy(i => i.MRItemId).ToListAsync();
        Assert.Equal(4, items.Count);

        var catalogue = items[0];
        Assert.Equal(("PCR-ABC-001", "PLC CPU 1214C", "SET"), (catalogue.PartNumber, catalogue.ItemDescription, catalogue.Unit));
        Assert.NotNull(catalogue.PartCatalogueRequestId);
        Assert.Null(catalogue.MaterialItemId);

        var material = items[1];
        Assert.Equal(("MAT-9", "Own text", "PCS"), (material.PartNumber, material.ItemDescription, material.Unit));
        Assert.NotNull(material.MaterialItemId);

        var typed = items[2];
        Assert.Equal("VLV-NEW-77", typed.PartNumber);
        Assert.False(typed.IsCatalogued);

        Assert.Null(items[3].PartNumber);
        Assert.False(items[3].IsCatalogued);

        var dto = await mr.GetByIdAsync(id!.Value);
        Assert.Equal(new[] { true, true, false, false }, dto!.Items.OrderBy(i => i.MRItemId).Select(i => i.IsCatalogued));
    }

    /// <summary>The data source of the registered parts, answered from a fixed list: the part whose number is the typed one by its letters and digits.</summary>
    private sealed class Parts(params RegisteredPart[] parts) : PEMS.Web.Definitions.IDefinedReads
    {
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(string key, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<List<T>> RowsAsync<T>(string key, object? filters = null, int take = 200, CancellationToken ct = default)
        {
            var typed = PEMS.Web.Definitions.SimilarNames.Key(filters?.GetType().GetProperty("partNumber")?.GetValue(filters) as string);
            return Task.FromResult(key == RegisteredPart.ExactSource ? parts.Where(p => PEMS.Web.Definitions.SimilarNames.Key(p.PartNumber) == typed).Cast<T>().Take(take).ToList() : new List<T>());
        }

        public Task<int> CountAsync(string key, CancellationToken ct = default) => Task.FromResult(0);
        public Task<string?> RunAsync(string key, object values, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }
}
