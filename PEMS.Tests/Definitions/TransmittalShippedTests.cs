using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1119: a new transmittal with its refusals, the snapshot of the official file of each document and its recipients, under Transmittal.Create,
/// and what sending and reissuing one writes.
/// </summary>
public sealed class TransmittalShippedTests
{
    private const string Create = "transmittal-create";

    private static async Task<PEMSDbContext> DbAsync()
    {
        var db = PemsDbContextFactory.CreateInMemory("tr-" + Guid.NewGuid());
        db.Projects.Add(new Project { ProjectId = 5, ProjectName = "JPC", ProjectCode = "JPC", IsActive = true });
        foreach (var (id, revision, held) in new[] { (1, "01", false), (2, "00", false), (3, "00", true) })
            db.Set<EngineeringDocument>().Add(new EngineeringDocument { DocumentId = id, DocumentNo = "D" + id, Title = "T" + id, RevisionNo = revision, IsOnHold = held, ProjectId = 5, IsActive = true });
        db.Set<DocumentRevision>().AddRange(new DocumentRevision { RevisionId = 10, DocumentId = 1, RevisionNo = "00" }, new DocumentRevision { RevisionId = 11, DocumentId = 1, RevisionNo = "01" });
        DocumentAttachment File(int id, int revision, bool official, bool active) => new()
        {
            AttachmentId = id, DocumentId = 1, DocumentRevisionId = revision, IsOfficial = official, IsActive = active, FileName = $"f{id}.pdf", FileHash = "h" + id, FileSize = 100 + id, UploadDate = new DateTime(2026, 12, 1)
        };
        db.DocumentAttachments.AddRange(File(20, 10, true, true), File(21, 11, false, true), File(22, 11, true, false), File(23, 11, true, true));
        await db.SaveChangesAsync();
        return db;
    }

    private static Task<ActionOutcome> Run(PEMSDbContext db, params (string Name, object? Value)[] changed)
    {
        var given = new Dictionary<string, object?>
        {
            ["transmittalNo"] = "TR-1", ["projectId"] = 5, ["from"] = "Eng", ["to"] = "", ["purpose"] = "IFA", ["recipients"] = "Ann | Client | ACME | yes\n | Vendor\nBob | Boss", ["documentIds"] = "1,2"
        };
        foreach (var (name, value) in changed) given[name] = value;
        return ShippedSteps.RunAsync(db, ShippedDefinitions.Payload("action", Create), "sara", ["Engineer"], given.Select(g => (g.Key, g.Value)).ToArray());
    }

    [Fact]
    public async Task A_new_transmittal_is_a_draft_with_the_official_file_of_each_document_and_its_recipients()
    {
        await using var db = await DbAsync();
        var outcome = await Run(db);
        Assert.True(outcome.Ok, outcome.FormError?.ToString());

        var made = await db.Set<Transmittal>().AsNoTracking().SingleAsync();
        Assert.Equal(("TR-1", 5, "Eng", "Ann; Bob", "IFA", "Draft", false), (made.TransmittalNo, made.ProjectId, made.From, made.To, made.Purpose, made.Status, made.ResponseRequired));
        Assert.Equal(DateTime.Today, made.TransmittalDate.Date);
        Assert.Equal([(1, "01", (int?)11, (int?)23, "f23.pdf", "h23", (long?)123), (2, "00", null, null, null, null, null)],
            (await db.Set<TransmittalItem>().Where(i => i.TransmittalId == made.TransmittalId).OrderBy(i => i.DocumentId).ToListAsync()).Select(i => (i.DocumentId, i.RevisionNo, i.DocumentRevisionId, i.DocumentAttachmentId, i.SnapshotFileName, i.SnapshotFileHash, i.SnapshotFileSize)));
        Assert.Equal([("Ann", "Client", "ACME", true), ("Bob", "External", null, false)],   // a line without a name is left out; an unknown type is External
            (await db.Set<TransmittalRecipient>().AsNoTracking().OrderBy(r => r.Name).ToListAsync()).Select(r => (r.Name, r.RecipientType, r.Organization, r.ResponseRequired)));
    }

    [Fact]
    public async Task Without_recipients_the_typed_receiver_is_kept()
    {
        await using var db = await DbAsync();
        Assert.True((await Run(db, ("recipients", null), ("to", "Client office"))).Ok);
        Assert.Equal("Client office", (await db.Set<Transmittal>().AsNoTracking().SingleAsync()).To);
        Assert.Empty(await db.Set<TransmittalRecipient>().AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData("documentIds", "", "at least one document")]
    [InlineData("documentIds", "1,3", "on hold")]
    [InlineData("recipients", " | Vendor", "at least one recipient")]
    [InlineData("transmittalNo", " ", "code is required")]
    public async Task A_refusal_writes_nothing(string field, string value, string message)
    {
        await using var db = await DbAsync();
        db.Set<Transmittal>().Add(new Transmittal { TransmittalId = 90, TransmittalNo = "TR-0", ProjectId = 5, From = "A", To = "B", IsActive = true });
        await db.SaveChangesAsync();

        var outcome = await Run(db, (field, value));
        Assert.False(outcome.Ok);
        Assert.Contains(message, outcome.FormError?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")) ?? "");
        Assert.Equal(90, (await db.Set<Transmittal>().AsNoTracking().SingleAsync()).TransmittalId);
        Assert.Empty(await db.Set<TransmittalItem>().AsNoTracking().ToListAsync());
    }

    [Fact]
    public void A_used_code_is_refused_by_the_unique_rule_of_the_model()   // the engine's check of the rule runs in SQL
    {
        var rule = ShippedDefinitions.Payload("model", "documents.transmittal")["unique"]!.AsArray().Single()!;
        Assert.Equal("transmittal-no", (string?)rule["fields"]!.AsArray().Single());
        Assert.Equal("This transmittal code already exists.", (string?)rule["message"]!["en"]);
    }

    [Fact]
    public void The_newest_revision_and_the_newest_file_come_first()
    {
        Assert.Equal("-id", (string?)Source("transmittal-chosen-revisions")["parameters"]!["sort"]![0]);
        Assert.Equal("-created-at", (string?)Source("transmittal-chosen-files")["parameters"]!["sort"]![0]);   // the upload date

        var rows = new ShippedRows(DateTime.Now, new()
        {
            ["transmittal-chosen-documents"] = [ShippedRows.Row(("id", 1), ("revisionNo", null))],
            ["transmittal-chosen-revisions"] = [ShippedRows.Row(("id", 12), ("document", 1), ("revisionNo", "00")), ShippedRows.Row(("id", 11), ("document", 1), ("revisionNo", "00"))],
            ["transmittal-chosen-files"] = [ShippedRows.Row(("id", 31), ("revision", 12), ("fileName", "new")), ShippedRows.Row(("id", 30), ("revision", 12), ("fileName", "old"))]
        }).Read("transmittal-chosen-snapshot", new Dictionary<string, string?> { ["ids"] = "1" });
        Assert.Equal(("00", 12, 31, "new"), (rows[0]["revisionNo"], rows[0]["revision"], rows[0]["file"], rows[0]["fileName"]));   // a document without a revision number is 00
    }

    /// <summary>The right to make one is Transmittal.Create alone, on the action and on every source it reads; the lists stay under Transmittal.View.</summary>
    [Fact]
    public void Making_a_transmittal_asks_the_create_right_and_reading_the_view_right()
    {
        Assert.Equal("Transmittal.Create", (string?)ShippedDefinitions.Payload("action", Create)["permission"]);
        foreach (var source in new[] { "chosen-documents", "chosen-revisions", "chosen-files", "chosen-snapshot", "documents-opts", "projects-opts" })
            Assert.Equal("Transmittal.Create", (string?)Source("transmittal-" + source)["permission"]);
        foreach (var page in new[] { "transmittals", "transmittal-details" })
            Assert.Equal("Transmittal.View", (string?)ShippedDefinitions.Payload("page", page)["permission"]);
        Assert.Equal("Transmittal.View", (string?)ShippedDefinitions.ContainerPayload("model", "documents.transmittal")["access"]!["rowAccess"]!["rules"]![0]!["permission"]);
    }

    [Fact]
    public void Sending_works_out_the_day_the_answer_is_due() => Assert.Contains("addWorkingDays", Effects("send").ToJsonString());

    [Fact]
    public void A_reissue_copies_the_transmittal_with_its_documents_and_recipients_and_links_it_to_the_old_one()
    {
        var clone = Effects("reissue")[0]!;
        Assert.Equal(("clone-record", "supersedes"), ((string?)clone["kind"], (string?)clone["link"]));
        Assert.Equal(2, clone["children"]!.AsArray().Count);
    }

    private static JsonArray Effects(string transition)
        => ShippedDefinitions.Load("flow", "documents.transmittal")["payload"]!["transitions"]!.AsArray().Single(t => (string?)t!["slug"] == transition)!["effects"]!.AsArray();

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
}
