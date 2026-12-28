using System.Text.Json.Nodes;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (B8b): the OCR and AI queue reads the files of the model ai.file under OCRProcessing.View, every file, also a switched-off one, newest first, as the deleted query did.</summary>
public sealed class OcrQueueShippedTests
{
    private static async Task<PEMSDbContext> DbAsync()
    {
        var db = PemsDbContextFactory.CreateInMemory("ocr-" + Guid.NewGuid());
        db.Set<EngineeringDocument>().Add(new EngineeringDocument { DocumentId = 1, DocumentNo = "DOC-001", Title = "T", ProjectId = 1, IsActive = true });
        DocumentAttachment File(int id, string status, int? document, bool active) => new()
        {
            AttachmentId = id, FileName = $"f{id}.pdf", FileExtension = ".pdf", FilePath = "/uploads/f" + id, AIStatus = status, DocumentId = document, IsActive = active, UploadDate = DateTime.Today
        };
        db.DocumentAttachments.AddRange(File(1, "Completed", 1, true), File(2, "Failed", null, false));
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task The_queue_holds_every_file_with_its_document_and_filters_by_status()
    {
        await using var db = await DbAsync();
        List<Dictionary<string, object?>> Read(params (string, string?)[] given) => InMemoryRecordSteps.Rows(db, "ocr-queue", given.ToDictionary(g => g.Item1, g => g.Item2));

        Assert.Equal([(1, "f1.pdf", "DOC-001", "Completed"), (2, "f2.pdf", null, "Failed")],
            Read().OrderBy(r => (int)r["attachmentId"]!).Select(r => ((int)r["attachmentId"]!, (string?)r["fileName"], (string?)r["documentNo"], (string?)r["aiStatus"])));
        Assert.Equal(1, Assert.Single(Read(("status", "Completed")))["attachmentId"]);
        Assert.Equal(["-created-at", "-id"], Payload("ocr-queue")["parameters"]!["sort"]!.AsArray().Select(s => (string?)s));   // the same order each time for one upload date
    }

    [Fact]
    public void The_counts_are_of_the_whole_table_by_status()
    {
        var parameters = Payload("ocr-counts")["parameters"]!;
        Assert.Null(parameters["where"]);
        Assert.Equal([("pending", "Pending"), ("processing", "Processing"), ("completed", "Completed"), ("failed", "Failed")],
            parameters["measures"]!.AsArray().Select(m => ((string?)m!["name"], (string?)m["where"]!["ai-status"])));
    }

    [Theory]
    [InlineData("ocr-queue")]
    [InlineData("ocr-counts")]
    public void Both_ask_the_right_the_queries_asked(string source)
    {
        Assert.Equal("OCRProcessing.View", (string?)Payload(source)["permission"]);
        Assert.Equal("OCRProcessing.View", (string?)Payload(source)["parameters"]!["permission"]);   // who holds it needs no right on the files themselves, as before
    }

    [Fact]
    public void The_retry_button_runs_the_analysis_with_the_right_it_had()
    {
        var action = ShippedDefinitions.Payload("action", "ocr-retry");
        Assert.Equal("OCRProcessing.Create", (string?)action["permission"]);
        Assert.Equal("ai-file-analyse", (string?)action["parameters"]!["steps"]![0]!["parameters"]!["action"]);
    }

    private static JsonObject Payload(string source) => ShippedDefinitions.Payload("data-source", source);
}
