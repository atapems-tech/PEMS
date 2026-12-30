using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (review of wave 2, finding 7): the knowledge-base entry of a written record is only planned and queued by the write (the step never awaits the embedding service); a background service
/// makes it. Pure: no host, no database.
/// </summary>
public sealed class RecordIndexQueueTests
{
    private static RecordModel Type() => ModelRecords.Parse("correspondence", "letter", ShippedDefinitions.Payload("model", "correspondence.letter"));

    [Fact]
    public void The_entry_is_planned_without_any_service_and_only_for_a_record_with_an_id_and_a_text()
    {
        var row = new Dictionary<string, object?> { ["id"] = 5, ["letter-number"] = "N-1", ["subject"] = "Pump", ["body"] = "<p>Hi</p>" };
        var entry = RecordIndex.Plan(Type(), row)!;
        Assert.Equal(("Letter", 5), (entry.Type, entry.Id));
        Assert.Equal(RecordIndex.Content(Type().Index!, row), entry.Content);

        Assert.Null(RecordIndex.Plan(Type(), new Dictionary<string, object?> { ["letter-number"] = "N-1" }));                  // no id
        Assert.Null(RecordIndex.Plan(Type(), new Dictionary<string, object?> { ["id"] = 5, ["subject"] = " " }));              // no text
    }

    [Fact]
    public async Task The_queue_hands_over_every_entry_of_a_large_import_in_order()
    {
        var queue = new RecordIndexQueue();
        for (var i = 1; i <= 20000; i++) Assert.True(queue.Publish(new RecordIndexEntry("Letter", i, "t" + i)));   // never blocks, never refuses
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var next = 0;
        await foreach (var entry in queue.ReadAllAsync(stop.Token))
        {
            Assert.Equal(++next, entry.Id);
            if (next == 20000) break;
        }
    }

    [Fact]
    public void The_write_pipeline_no_longer_awaits_the_knowledge_base()
    {
        var root = SupportedReleases.RepoRoot();
        var index = File.ReadAllText(Path.Combine(root, "PEMS.Web", "Definitions", "RecordIndex.cs"));
        var service = index[..index.IndexOf("public sealed record RecordIndexEntry", StringComparison.Ordinal)];
        Assert.DoesNotContain("IndexAsync", service);
        Assert.DoesNotContain("await", service[service.IndexOf("public static void Apply", StringComparison.Ordinal)..]);
    }
}
