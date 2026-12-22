using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Documents;

namespace PEMS.Tests.Engineering;

/// <summary>
/// طبق Phase E-02 (بخش Comments از سند Remediation Directive، §16-17/§55): چرخه‌ی کامنت باید
/// قابل ردیابی باشد - کامنت اصلی هرگز رونویسی نشود، پاسخ/بستن در فیلدهای جدا ثبت شوند.
/// SCRUM-1250 (wave 2g): the comments are the rows of the model vdr.comment (read and written through IRecordRows / IRecordCreator); the model's own formulas (response date, closed date) run on a
/// running main, here the service is checked for what it sends and what it reads back.
/// </summary>
public class DocumentCommentServiceTests
{
    private static (PEMS.Persistence.Context.PEMSDbContext ctx, DocumentCommentService service, FakeRecordRows rows) Seed(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory(dbName);
        var rows = new FakeRecordRows();
        return (ctx, new DocumentCommentService(ctx, rows, rows), rows);
    }

    private static Dictionary<string, object?> Row(FakeRecordRows rows, int id) => rows.Rows["vdr.comment"].Single(r => Convert.ToInt32(r["id"]) == id);

    [Fact]
    public async Task AddCommentAsync_CreatesComment_WithCategoryAndDueDate()
    {
        var (_, service, rows) = Seed(nameof(AddCommentAsync_CreatesComment_WithCategoryAndDueDate));

        var due = DateTime.Now.AddDays(7);
        var commentId = await service.AddCommentAsync(5, "Please clarify operating pressure", "Reviewer A",
            category: "Technical", severity: "Major", requiredAction: "Update datasheet", dueDate: due);

        var comment = Row(rows, commentId);
        Assert.Equal(5, comment["vdr-item"]);
        Assert.Equal("Please clarify operating pressure", comment["comment-text"]);
        Assert.Equal("Technical", comment["comment-category"]);
        Assert.Equal("Major", comment["comment-severity"]);
        Assert.Equal(due, comment["due-date"]);
        Assert.Equal("OpenComment", comment["action-status"]);
    }

    [Fact]
    public async Task AddCommentAsync_NumbersTheCommentsOfADocumentOnePerDocument()
    {
        var (_, service, rows) = Seed(nameof(AddCommentAsync_NumbersTheCommentsOfADocumentOnePerDocument));

        var first = await service.AddCommentAsync(5, "a", "A");
        var second = await service.AddCommentAsync(5, "b", "A");
        var other = await service.AddCommentAsync(6, "c", "A");

        Assert.Equal("C-001", Row(rows, first)["comment-no"]);
        Assert.Equal("C-002", Row(rows, second)["comment-no"]);
        Assert.Equal("C-001", Row(rows, other)["comment-no"]);   // the number counts the comments of the document, not of the table
    }

    [Fact]
    public async Task AddCommentAsync_Refused_ThrowsTheRefusal()
    {
        var (_, service, rows) = Seed(nameof(AddCommentAsync_Refused_ThrowsTheRefusal));
        rows.Refusal = "refused by the model";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AddCommentAsync(5, "a", "A"));
        Assert.Equal("refused by the model", ex.Message);
    }

    [Fact]
    public async Task RecordResponseAsync_SetsResponse_WithoutOverwritingOriginalComment()
    {
        var (_, service, rows) = Seed(nameof(RecordResponseAsync_SetsResponse_WithoutOverwritingOriginalComment));
        var commentId = await service.AddCommentAsync(5, "Update operating pressure", "Process Reviewer");

        await service.RecordResponseAsync(commentId, "Updated in Rev 03");

        var comment = Row(rows, commentId);
        Assert.Equal("Update operating pressure", comment["comment-text"]); // اصل کامنت دست‌نخورده
        Assert.Equal("Updated in Rev 03", comment["response-text"]);
        Assert.Equal("Verified", comment["action-status"]);   // a response to an open comment is ready for the discipline engineer
    }

    [Fact]
    public async Task SetActionStatusAsync_UpdatesStatus_ThroughFullLifecycle()
    {
        var (_, service, rows) = Seed(nameof(SetActionStatusAsync_UpdatesStatus_ThroughFullLifecycle));
        var commentId = await service.AddCommentAsync(5, "Check tolerance", "QA");

        await service.SetActionStatusAsync(commentId, "OpenComment");
        Assert.Equal("OpenComment", Row(rows, commentId)["action-status"]);

        await service.RecordResponseAsync(commentId, "Fixed");
        await service.SetActionStatusAsync(commentId, "Verified");
        Assert.Equal("Verified", Row(rows, commentId)["action-status"]);

        await service.SetActionStatusAsync(commentId, "Closed");
        Assert.Equal("Closed", Row(rows, commentId)["action-status"]);
    }

    [Fact]
    public async Task SetActionStatusAsync_OfAMissingComment_DoesNothing()
    {
        var (_, service, rows) = Seed(nameof(SetActionStatusAsync_OfAMissingComment_DoesNothing));

        await service.SetActionStatusAsync(999, "Closed");

        Assert.DoesNotContain(rows.Calls, c => c.Operation == "update");
    }

    [Fact]
    public async Task GetForDocumentAsync_ReturnsOnlyCommentsForThatDocument()
    {
        var (_, service, _) = Seed(nameof(GetForDocumentAsync_ReturnsOnlyCommentsForThatDocument));

        await service.AddCommentAsync(5, "Comment for doc 1", "A");
        await service.AddCommentAsync(6, "Comment for doc 2", "B");

        var results = await service.GetForDocumentAsync(5);

        Assert.Single(results);
        Assert.Equal("Comment for doc 1", results[0].CommentText);
    }
}
