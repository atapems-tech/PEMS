extern alias VendorTool;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-289, SCRUM-290: the report of an installation goes into the ledger of the vendor; one that was changed or comes from another one does not.</summary>
public sealed class VersionReportTests : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly ClientLedger _clients;
    private readonly ReportLedger _reports;
    private readonly CustomerInstall _install;

    public VersionReportTests()
    {
        _clients = new ClientLedger(_vendor.Ledger, new VersionLedger(_vendor.Ledger), _vendor.Time);
        _reports = new ReportLedger(_vendor.Ledger, _clients, _vendor.Time);
        _install = new CustomerInstall(_vendor.Trusted);
    }

    public void Dispose()
    {
        _install.Dispose();
        _vendor.Dispose();
    }

    private static string Signed(CustomerInstall install, string version, string? licence = null, DateTimeOffset? at = null, params ReportedUpdate[] updates)
    {
        var keys = new FileInstallKeyStore(install.Dir);
        using var signer = keys.Load() ?? keys.Create();
        return VersionReportFile.Create(new VersionReport
        {
            CreatedUtc = at ?? install.Time.GetUtcNow(), Product = version, Modules = [new ListPart("desk", ListPart.Module, "1.2.0")], InstallPub = "", LicenceId = licence,
            InstallId = licence is null ? null : "INSTALL", Updates = updates,
        }, signer);
    }

    [Fact]
    public void A_report_enters_the_version_and_what_came_of_the_delivered_file()
    {
        var day = new DateOnly(2026, 11, 1);
        _clients.Deploy(new("CUST-0001", "Main site", null, "2027.1.0", "desk 1.0.0", day), "tester");
        _clients.DeliverMade("CUST-0001", "2027.2.0", "one.pemsupdate", "aa", day, "download", "tester");
        _clients.DeliverMade("CUST-0001", "2027.3.0", "two.pemsupdate", "bb", day, "download", "tester");
        var at = _install.Time.GetUtcNow();

        var told = _reports.TakeIn(Signed(_install, "2027.2.0", updates:
        [
            new("aa", "2027.1.0", "2027.2.0", "Done", null, at), new("aa", "2027.1.0", "2027.2.0", "WentBack", "NotReady", at.AddDays(-1)),
            new("bb", "2027.2.0", "2027.3.0", "Refused", "GivenUp", at),
        ]), "CUST-0001", null, "tester");

        Assert.Contains("the ledger had 2027.1.0", told);
        Assert.Equal(("2027.2.0", "desk 1.2.0", "Main site"), (_clients.Deployments().Single().Version, _clients.Deployments().Single().Modules, _clients.Deployments().Single().Site));
        Assert.Equal(["installed", "delivered"], _clients.Deliveries().OrderBy(d => d.File).Select(d => d.Result));
        Assert.Equal("2027.2.0", _reports.Newest().Single().Report.Product);
        Assert.Throws<InvalidOperationException>(() => _reports.TakeIn(Signed(_install, "2027.1.0", at: at.AddDays(-2)), "CUST-0001", null, "tester"));
    }

    [Fact]
    public void A_changed_report_is_refused()
    {
        var text = ActivationFlowTests.FlipSignature(Signed(_install, "2027.2.0"));
        Assert.Equal(LicenseFailure.BadSignature, VersionReportFile.Read(text).Failure);
        Assert.Throws<InvalidOperationException>(() => _reports.TakeIn(text, "CUST-0001", "Main site", "tester"));
        Assert.Empty(_clients.Deployments());
    }

    [Fact]
    public async Task The_licence_says_whose_report_it_is_and_another_installation_cannot_use_it()
    {
        var request = await _install.Manager.CreateRequestAsync(RequestTypes.Activation, "CUST-0001", "ORD-1", null);
        _vendor.Issue(request.FileText);
        var licence = _vendor.Ledger.Licences("CUST-0001").Single().LicenceId;

        Assert.StartsWith("CUST-0001, Main site", _reports.TakeIn(Signed(_install, "2027.2.0", licence), null, "Main site", "tester"));
        using var other = new CustomerInstall(_vendor.Trusted);
        Assert.Throws<InvalidOperationException>(() => _reports.TakeIn(Signed(other, "2027.2.0", licence), null, "Main site", "tester"));
    }
}
