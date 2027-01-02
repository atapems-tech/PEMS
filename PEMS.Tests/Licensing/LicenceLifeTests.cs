extern alias VendorTool;
using System.Text;
using PEMS.Licensing;
using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Formats;
using PEMS.Web.Licensing;
using PEMS.Web.Services;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-359: the life of a licence through both programs, as the page of the client and the page of the vendor do it, with a signing key made here.</summary>
public sealed class LicenceLifeTests : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly CustomerInstall _client;
    private readonly LicenseStateHolder _state = new();

    public LicenceLifeTests() => _client = new CustomerInstall(_vendor.Trusted, _vendor.Time.GetUtcNow());

    public void Dispose()
    {
        _client.Dispose();
        _vendor.Dispose();
    }

    private LicencePageService Page => new(_client.Manager, new LicenceChecker(_client.Manager, _state));

    private async Task UploadAsync(string licence) => Assert.True((await Page.ApplyAsync(Encoding.UTF8.GetBytes(licence))).Success);

    /// <summary>The page of the vendor with this key: it begins with the last licence, and <paramref name="choose"/> is what the operator changes.</summary>
    private string Make(string key, Action<LicenceForm> choose)
    {
        var request = _vendor.Validator.Validate(key, _vendor.Time.GetUtcNow()).Payload!;
        var form = LicenceForm.For(request, _vendor.Ledger.LastOf(request), null);
        choose(form);
        return _vendor.Issue(key, form.ToOptions(_vendor.Time.GetUtcNow()));
    }

    private LedgerRow? GivenFor(string key) => _vendor.Issuer.GivenFor(_vendor.Validator.Validate(key, _vendor.Time.GetUtcNow()));

    [Fact]
    public async Task A_licence_is_made_installed_given_again_renewed_moved_and_withdrawn()
    {
        // a new installation shows its key; the vendor makes the licence for a new client
        Assert.Equal(nameof(LicenseState.ActivationRequired), (await Page.StatusAsync()).State);
        var key = await Page.KeyAsync();
        var client = _vendor.Ledger.ClientNamed("Another Example Co", "tester", _vendor.Time.GetUtcNow()).CustomerRef;
        var licence = Make(key, f => (f.CustomerRef, f.Type, f.NotAfter) = (client, LicenseTypes.Term, "1406/08/30"));
        await UploadAsync(licence);
        var shown = await Page.StatusAsync();
        Assert.Equal((nameof(LicenseState.Active), LicenseTypes.Term), (shown.State, shown.LicenceType));

        // the ledger knows it by the numbers the client reads on the page
        var row = Assert.Single(_vendor.Ledger.Licences());
        Assert.Equal((client, shown.Installation, "active"), (row.CustomerRef, row.InstallId, row.Status));
        Assert.StartsWith(shown.Machine!, row.FpHash);

        // the same key again: the same file, and no second licence
        Assert.Equal(licence, _vendor.Issuer.GiveAgain(GivenFor(key)!, "tester"));
        Assert.Single(_vendor.Ledger.Licences());

        // ten months later, with a key of that day
        var soon = await Page.KeyAsync();
        foreach (var time in new[] { _vendor.Time, _client.Time }) time.Advance(TimeSpan.FromDays(300));
        var renewal = await Page.KeyAsync();
        Assert.NotEqual(soon, renewal);
        Assert.False(_vendor.Validator.Validate(renewal, _vendor.Time.GetUtcNow()).HasWarnings);
        await UploadAsync(Make(renewal, f => f.NotAfter = "1407/08/30"));
        Assert.True((await Page.StatusAsync()).DaysLeft > 365);

        // another machine: closed until the licence is moved
        _client.Signals = FakeSignals.OtherMachine();
        _client.Rebuild();
        await _client.Manager.CheckAsync(CheckReason.Startup);
        Assert.Equal(nameof(LicenseState.Restricted), (await Page.StatusAsync()).State);
        var moved = await Page.KeyAsync();
        await UploadAsync(Make(moved, f => f.NotAfter = "1407/08/30"));
        Assert.Equal(nameof(LicenseState.Active), (await Page.StatusAsync()).State);

        // withdrawn: no file for its key any more, no licence that follows it, and the ledger tells the whole story
        _vendor.Issuer.Revoke(_vendor.Ledger.Licences().Last().LicenceId, "the contract ended", "tester");
        Assert.Null(GivenFor(moved));
        Assert.True(_vendor.Validator.Validate(await Page.KeyAsync(), _vendor.Time.GetUtcNow()).HasFailures);
        Assert.Equal([(client, "superseded", 0), (client, "superseded", 0), (client, "revoked", 1)],
            _vendor.Ledger.Licences().Select(l => (l.CustomerRef, l.Status, l.TransferCount)));
        Assert.Equal(["issue", "give_again", "issue", "issue", "revoke"],
            _vendor.Ledger.AuditLog().Select(a => a.Action).Where(a => a is "issue" or "give_again" or "revoke"));
        Assert.True(_vendor.Ledger.VerifyAuditChain());
    }

    [Fact]
    public async Task A_licence_made_before_the_ledger_is_taken_in_and_renewed_like_any_other()
    {
        await UploadAsync(_vendor.Issue(await Page.KeyAsync()));
        using var ledger = new VendorSide();
        Assert.True(ledger.Issuer.Import(_vendor.Ledger.GetLicenceText("LIC-000001")!, null, _vendor.Trusted, "tester").Ok);

        var request = ledger.Validator.Validate(await Page.KeyAsync(), ledger.Time.GetUtcNow()).Payload!;
        var form = LicenceForm.For(request, ledger.Ledger.LastOf(request), null);
        Assert.Equal((RequestTypes.Renewal, "CUST-0001", "FAKE-EDITION", "FAKE-MODULE-A"), (request.RequestType, form.CustomerRef, form.Edition, form.OtherModules));
    }
}
