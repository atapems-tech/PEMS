using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: the product connects with EnableRetryOnFailure, which refuses every command in a transaction opened outside the context's execution strategy. Seven writes of the record engine did that: they
/// passed all light tests (no SQL Server) and failed in the running product. The engine opens a transaction through RecordTransaction, or inside its own CreateExecutionStrategy.
/// </summary>
public sealed class RecordTransactionTests
{
    [Fact]
    public void Every_file_of_the_product_that_opens_a_transaction_runs_it_in_the_execution_strategy()
    {
        var root = SupportedReleases.RepoRoot();
        var wrong = new[] { "PEMS.Web", "PEMS.Persistence", "PEMS.WorkflowPlatform" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Name.Contains("/obj/") && !f.Name.Contains("/bin/"))
            .Where(f => File.ReadAllText(f.File) is var text && text.Contains(".BeginTransactionAsync(") && !text.Contains(".CreateExecutionStrategy()"))
            .Select(f => f.Name).ToList();
        Assert.Empty(wrong);
    }
}
