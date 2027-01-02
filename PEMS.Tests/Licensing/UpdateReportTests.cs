extern alias VendorTool;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-1593: one report with every fault and conflict goes to the supplier, whose choices come back inside the next file. SCRUM-1594: no file brings data of the
/// users.</summary>
public sealed class UpdateReportTests : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly ReportLedger _reports;
    private readonly ClientLedger _clients;

    public UpdateReportTests()
    {
        _clients = new ClientLedger(_vendor.Ledger, new VersionLedger(_vendor.Ledger), _vendor.Time);
        _reports = new ReportLedger(_vendor.Ledger, _clients, _vendor.Time);
    }

    public void Dispose() => _vendor.Dispose();

    private static readonly UpdateConflict Form = new("model/desk.item#/forms/item.new", UpdateConflict.SealOf("{}"), null, "{}", """{"a":1}""");
    private static readonly UpdateConflict Row = new("reference-data/unit#KG", "seal", null, null, null, ["name"]);

    private static string Signed(ReportedAttempt attempt)
    {
        using var signer = InstallKeyVerifier.ForOneFile();
        return VersionReportFile.Create(new VersionReport { CreatedUtc = attempt.AtUtc, Product = "2027.1.0", Modules = [], InstallPub = "", Attempt = attempt }, signer);
    }

    private static ReportedAttempt Refused(params UpdateConflict[] conflicts) => new("2027.1.0", "2027.2.0", "Refused", "Checks", DateTimeOffset.UtcNow,
        [new("update.room", "Stop", "no room", "make room"), new("update.licence", "Stop", "it ended", null), new("update.misfit", "Stop", "fits nowhere", null)], conflicts, []);

    [Fact]
    public void A_report_with_three_faults_and_two_conflicts_waits_for_both_choices()
    {
        _reports.TakeIn(Signed(Refused(Form, Row)), "CUST-0001", "Main site", "tester");
        Assert.Equal((3, 2), (_reports.Newest().Single().Report.Attempt!.Checks.Count, _reports.Undecided("CUST-0001", "Main site").Count));

        _reports.Decide("CUST-0001", "Main site", new(Form.Place, Form.Seal, ConflictChoice.Product), "tester");
        Assert.Equal([Row.Place], _reports.Undecided("CUST-0001", "Main site").Select(c => c.Place));
        Assert.Throws<InvalidOperationException>(() => _reports.Decide("CUST-0001", "Main site", new(Row.Place, Row.Seal, ConflictChoice.Edited, "{}"), "tester"));
        Assert.Throws<InvalidOperationException>(() => _reports.Decide("CUST-0001", "Main site", new(Form.Place, Form.Seal, ConflictChoice.Edited, "{"), "tester"));
        _reports.Decide("CUST-0001", "Main site", new(Row.Place, Row.Seal, ConflictChoice.Client), "tester");
        Assert.Empty(_reports.Undecided("CUST-0001", "Main site"));
        Assert.Equal([ConflictChoice.Product, ConflictChoice.Client], _reports.Decisions("CUST-0001", "Main site").Select(d => d.Choice));
    }

    [Fact]
    public void An_installation_that_stopped_is_told_and_enters_no_version()
    {
        var told = _reports.TakeIn(Signed(Refused() with { From = null, Result = ReportedAttempt.NotInstalled }), "CUST-0001", "Main site", "tester");
        Assert.Contains("stopped", told);
        Assert.Empty(_clients.Deployments());
    }

    [Fact]
    public void The_choices_stand_in_the_signed_file_of_the_same_version()
    {
        using var made = new MadeVersions();
        var decision = new ConflictDecision(Form.Place, Form.Seal, ConflictChoice.Edited, """{"a":2}""");
        var file = made.Updates.Build("CUST-0001", "2027.1.0", "2027.2.0", made.Key.Signer, Path.Combine(made.Dir, "decided"), "tester", decisions: [decision]);
        var list = UpdateFile.Read(file, made.Key.Trust).List!.List;
        Assert.Equal(("2027.2.0", decision), (list.Product, Assert.Single(list.Decisions!)));
        Assert.Empty(UpdateFile.Check(file, made.Installed("2027.1.0"), made.Key.Trust));
        Assert.Null(UpdateFile.Read(made.File("plain"), made.Key.Trust).List!.List.Decisions);
    }

    [Theory]
    [InlineData("Violation of UNIQUE KEY constraint 'UQ_A'. The duplicate key value is (Jane Doe, 12).", "Jane Doe")]
    [InlineData("Conversion failed when converting the nvarchar value 'private text' to data type int.", "private text")]
    [InlineData("Truncated value: 'my long secret'.", "my long")]
    [InlineData("Login failed for user 'OFFICE\\jane'.", "jane")]
    [InlineData("Could not open C:\\Users\\jane\\file.txt", "jane")]
    [InlineData("Server=db7;Database=x;User Id=sa;Password=abc!1", "abc!1")]
    [InlineData("Server=db7;Database=x;User Id=sa;Password=abc!1", "db7")]
    public void A_report_holds_no_value_no_person_and_no_password(string message, string hidden)
        => Assert.DoesNotContain(hidden, ReportText.Clean(message));

    [Theory]
    [InlineData("wwwroot/uploads/photo.png")]
    [InlineData("env/demo.env")]
    [InlineData("appsettings.Production.json")]
    public void A_file_with_data_of_the_users_is_refused_by_the_supplier_and_at_the_client(string path)
    {
        Assert.Equal([path], ShippedContent.Foreign([path, "PEMS.Web.dll"], _ => null, _ => null));
        using var made = new MadeVersions();
        var (old, target) = (made.Installed("2027.1.0"), made.Installed("2027.2.0"));
        var more = Path.Combine(target, path);
        Directory.CreateDirectory(Path.GetDirectoryName(more)!);
        File.WriteAllText(more, "x");
        var released = ProductFolder.ListOf(target, made.Key.Trust).Value!.List;
        var list = released with { Files = [.. released.Files, new ListFile(path, 1, ProductFolder.HashOf(more))] };
        var file = Path.Combine(made.Dir, "bad.pemsupdate");
        using (var output = File.Create(file))
            UpdateFile.Write(output, ListSigner.Sign(ProductListFile.ToBytes(UpdateFile.ListOf(ProductFolder.ListOf(old, made.Key.Trust).Value!, list)), made.Key.Signer),
                ListSigner.Sign(ProductListFile.ToBytes(list), made.Key.Signer), list.Files.Select(f => (f, Path.Combine(target, f.Path))));
        Assert.Contains(new UpdateRefusal(UpdateProblem.UserData, path), UpdateFile.Check(file, old, made.Key.Trust));
    }

    [Fact]
    public void A_list_for_a_table_of_the_users_is_refused_and_one_of_the_basics_is_not()
    {
        static byte[] Module(string model) => System.Text.Encoding.UTF8.GetBytes(
            """{"kind":"module","key":"erm","payload":{"seed":{"x":{"payload":{"lists":[{"key":"l","model":"@","rows":[{"key":"A"}]}]}}}}}""".Replace("@", model));
        Assert.Empty(ShippedContent.ForeignIn([Module("erm.level")], null));
        Assert.Equal(["erm.entry"], ShippedContent.ForeignIn([Module("erm.entry")], null));
    }
}
