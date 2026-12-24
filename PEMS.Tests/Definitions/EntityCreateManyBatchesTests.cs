using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: <c>batch</c> of <c>entity.createMany</c>: a snapshot of any size, batch by batch in one transaction, as the shipped shift handover uses it.</summary>
public sealed class EntityCreateManyBatchesTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Items() => (JsonObject)ShippedDefinitions.Payload("action", "shift-handover-prepare")["parameters"]!["steps"]!.AsArray().OfType<JsonObject>()
        .Single(s => (string?)s["as"] == "items")["parameters"]!;

    [Fact]
    public void The_shift_handover_copies_any_number_of_rows()
    {
        var items = Items();
        Assert.Equal("entity.createMany", (string?)ShippedDefinitions.Payload("action", "shift-handover-prepare")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "items")!["handler"]);
        Assert.Empty(new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters(items));
        Assert.Equal(1000, EntityCreateManyBatches.Size(items));
        Assert.Equal(int.MaxValue, EntityCreateManyBatches.Cap(items, EntityCreateManyAction.MaxRows));
        Assert.All(items["sources"]!.AsArray(), s => Assert.Null(s!["limit"]));
    }

    [Theory]
    [InlineData("{ }", null, 5000)]                              // as before: one save of at most 5000 rows
    [InlineData("""{ "limit": 20 }""", null, 20)]
    [InlineData("""{ "batch": 100 }""", 100, int.MaxValue)]
    [InlineData("""{ "batch": 100, "limit": 300 }""", 100, 300)] // a limit still refuses more
    public void The_cap_is_the_limit_else_none_with_batch(string json, int? size, int cap)
        => Assert.Equal((size, cap), (EntityCreateManyBatches.Size(Obj(json)), EntityCreateManyBatches.Cap(Obj(json), EntityCreateManyAction.MaxRows)));

    [Theory]
    [InlineData("0")]
    [InlineData("5001")]
    [InlineData("\"many\"")]
    public void A_batch_is_a_whole_number_from_1_to_5000(string batch)
    {
        var errors = new List<DefinitionFieldError>();
        EntityCreateManyBatches.Check(Obj($$"""{ "batch": {{batch}} }"""), errors);
        Assert.Equal("/batch", Assert.Single(errors).Pointer);
    }

    [Theory]
    [InlineData(3)]      // three saves
    [InlineData(null)]   // one save
    public async Task Every_row_is_written_and_a_written_batch_is_let_go(int? size)
    {
        await using var db = PemsDbContextFactory.CreateInMemory("batches-" + Guid.NewGuid());   // it goes on without a transaction: the in-memory store has none
        var before = new QCDiscipline { Code = "CIV", Name = "Civil", IsActive = true };
        db.Add(before);
        await db.SaveChangesAsync();

        await EntityCreateManyBatches.SaveAsync(db, Enumerable.Range(1, 8).Select(i => (object)new LetterTemplate { Name = "T" + i, LetterType = "Unit", Subject = "s" }).ToList(), size, default);

        Assert.Equal(Enumerable.Range(1, 8).Select(i => "T" + i), await db.LetterTemplates.AsNoTracking().OrderBy(t => t.LetterTemplateId).Select(t => t.Name).ToListAsync());
        Assert.Equal(EntityState.Unchanged, db.Entry(before).State);   // what was read or written before the step stays known
        Assert.Equal(size is null ? 8 : 0, db.ChangeTracker.Entries<LetterTemplate>().Count());
    }
}
