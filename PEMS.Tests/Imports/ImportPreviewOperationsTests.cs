using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Imports;
using PEMS.Web.Functions.Imports;
using PEMS.Web.Security;

namespace PEMS.Tests.Imports;

/// <summary>SCRUM-948: validate keeps the result under a user-bound token and writes nothing, the preview shows it, commit writes once from the kept file,
/// another user or a refused kind sees nothing, and a file without valid rows cannot be committed.</summary>
public class ImportPreviewOperationsTests
{
    private sealed class User(int? id, params string[] roles) : ICurrentUserService
    {
        public int? UserId => id;
        public string? UserName => id is null ? null : "u" + id;
        public string? FullName => UserName;
        public bool IsAuthenticated => id is not null;
        public IReadOnlyList<string> Roles => roles;
    }

    private sealed class FakeKind(int accepted, int rejected, bool allowed = true) : IImportPreviewKind
    {
        public int Commits;
        public string Kind => "fake";
        public Task<bool> CanUseAsync() => Task.FromResult(allowed);
        public Task<ImportPreviewOutcome> RunAsync(byte[] file, bool commit)
        {
            if (commit) Commits++;
            var rows = Enumerable.Range(1, accepted).Select(i => new ImportPreviewRow(i, "R" + i, true, "Accepted", ""))
                .Concat(Enumerable.Range(accepted + 1, rejected).Select(i => new ImportPreviewRow(i, "R" + i, false, "Rejected", "bad"))).ToList();
            return Task.FromResult(new ImportPreviewOutcome(accepted + rejected, accepted, rejected, commit, accepted > 0, "", rows));
        }
        public byte[]? ErrorReport(ImportPreviewOutcome outcome) => outcome.RowsRejected > 0 ? [9] : null;
    }

    private static ImportPreviewFunctions Ops(IImportPreviewKind kind, IMemoryCache cache, int? user = 1) => new([kind], cache, new User(user));

    [Fact]
    public async Task Validate_keeps_a_preview_and_commit_writes_it_once()
    {
        var kind = new FakeKind(2, 1); var cache = new MemoryCache(new MemoryCacheOptions());
        var v = await Ops(kind, cache).ValidateAsync("FAKE", [1]);
        Assert.True(v.Success); Assert.NotNull(v.NewId); Assert.Equal(0, kind.Commits);

        var head = (await Ops(kind, cache).SummaryAsync(v.NewId!)).Single();
        Assert.Equal((3, 2, 1, false, true, true), (head.RowsRead, head.RowsAccepted, head.RowsRejected, head.Committed, head.CanCommit, head.HasRejected));
        Assert.Equal(3, (await Ops(kind, cache).RowsAsync(v.NewId!)).Count);
        Assert.Empty(await Ops(kind, cache, user: 2).SummaryAsync(v.NewId!));          // another user sees nothing
        Assert.False((await Ops(kind, cache, user: 2).CommitAsync(v.NewId!)).Success);

        var c = await Ops(kind, cache).CommitAsync(v.NewId!);
        Assert.True(c.Success); Assert.Equal(1, kind.Commits);
        Assert.True((await Ops(kind, cache).SummaryAsync(c.NewId!)).Single().Committed);
        Assert.False((await Ops(kind, cache).CommitAsync(v.NewId!)).Success);            // the preview token is spent
        Assert.False((await Ops(kind, cache).CommitAsync(c.NewId!)).Success);            // a saved result is not saved twice
        Assert.Equal(1, kind.Commits);
        Assert.True((await Ops(kind, cache).ErrorsAsync(c.NewId!)).Success);
    }

    [Fact]
    public async Task No_valid_rows_a_refused_kind_or_a_bad_file_keep_nothing_to_commit()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var none = new FakeKind(0, 2);
        var v = await Ops(none, cache).ValidateAsync("fake", [1]);
        Assert.False((await Ops(none, cache).CommitAsync(v.NewId!)).Success);
        Assert.Equal(0, none.Commits);

        Assert.False((await Ops(new FakeKind(1, 0, allowed: false), cache).ValidateAsync("fake", [1])).Success);
        Assert.False((await Ops(none, cache).ValidateAsync("other", [1])).Success);
        Assert.Equal("Rcm_Err_ImportFileInvalid", (await Ops(none, cache).ValidateAsync("fake", [])).Error);
        Assert.Equal("Rcm_Err_ImportTokenExpired", (await Ops(none, cache).CommitAsync("missing")).Error);
        Assert.False((await Ops(new FakeKind(1, 0), cache).ErrorsAsync((await Ops(new FakeKind(1, 0), cache).ValidateAsync("fake", [1])).NewId!)).Success);
    }
}
