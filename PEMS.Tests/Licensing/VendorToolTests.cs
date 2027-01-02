extern alias VendorTool;
using System.IO.Compression;
using PEMS.Licensing;
using PEMS.Licensing.Formats;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

public class VendorToolTests
{
    private static async Task<string> RequestText(CustomerInstall install) => (await install.Manager.CurrentRequestAsync()).FileText;

    [Fact]
    public async Task Changing_one_byte_of_the_request_makes_the_vendor_tool_reject_it()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var text = await RequestText(install);
        Assert.False(vendor.Validator.Validate(text, vendor.Time.GetUtcNow()).HasFailures);

        var tampered = ActivationFlowTests.FlipSignature(text);
        var report = vendor.Validator.Validate(tampered, vendor.Time.GetUtcNow());
        Assert.True(report.HasFailures);
        Assert.Contains(report.Items, i => i.Name == "signature" && i.Status == CheckStatus.Fail);

        // A change in the payload (re-encoded) breaks the signature too.
        var payloadStart = text.IndexOf("\"payload\": \"", StringComparison.Ordinal) + 12;
        var changed = text.Remove(payloadStart + 5, 1).Insert(payloadStart + 5, text[payloadStart + 5] == 'A' ? "B" : "A");
        Assert.True(vendor.Validator.Validate(changed, vendor.Time.GetUtcNow()).HasFailures);
    }

    [Fact]
    public async Task A_key_has_one_licence_and_a_lost_file_is_given_again_as_it_was()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var text = await RequestText(install);
        var licence = vendor.Issue(text);
        Assert.False(vendor.Issuer.Issue(text, vendor.Options(), vendor.Signer, "tester").Issued);

        var given = vendor.Issuer.GivenFor(vendor.Validator.Validate(text, vendor.Time.GetUtcNow()));
        Assert.Equal(licence, vendor.Issuer.GiveAgain(given!, "tester"));
        Assert.Single(vendor.Ledger.Licences());
        Assert.Equal("give_again", vendor.Ledger.AuditLog().Last().Action);
        Assert.Null(vendor.Issuer.GivenFor(vendor.Validator.Validate(ActivationFlowTests.FlipSignature(text), vendor.Time.GetUtcNow())));

        vendor.Issuer.Revoke(given!.LicenceId, "wrong last day", "tester");       // a corrected licence for the same key
        Assert.NotEqual(licence, vendor.Issue(text));
    }

    [Fact]
    public async Task Unknown_customer_blocks_issuing()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var report = vendor.Validator.Validate(await RequestText(install), vendor.Time.GetUtcNow(), "CUST-9999");
        Assert.Contains(report.Items, i => i.Name == "customer" && i.Status == CheckStatus.Fail);

        var unnamed = (await install.Manager.CurrentRequestAsync()).Key;
        Assert.False(vendor.Issuer.Issue(unnamed, vendor.Options() with { CustomerRef = null }, vendor.Signer, "tester").Issued);
    }

    [Fact]
    public async Task Issue_sequence_is_gapless_and_every_issue_is_in_the_ledger_with_an_audit_entry()
    {
        using var vendor = new VendorSide();
        for (var n = 0; n < 3; n++)
        {
            using var install = new CustomerInstall(vendor.Trusted) { Signals = SignalsFor(n) };
            vendor.Issue(await RequestText(install));
        }
        Assert.Equal(new long[] { 1, 2, 3 }, vendor.Ledger.Licences().Select(l => l.IssueSeq));
        Assert.Equal(3, vendor.Ledger.AuditLog().Count(a => a.Action == "issue"));
        Assert.True(vendor.Ledger.VerifyAuditChain());
    }

    [Fact]
    public async Task A_failing_issue_leaves_no_ledger_row_and_no_nonce()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var text = await RequestText(install);
        var bad = vendor.Options() with { Limits = new Dictionary<string, int> { ["users"] = 5 } };
        var result = vendor.Issuer.Issue(text, bad, vendor.Signer, "tester");
        Assert.False(result.Issued);
        Assert.Contains("no user limit", result.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(vendor.Ledger.Licences());
        Assert.Null(vendor.Ledger.WitnessFor(result.Report.Payload!.Install.InstallId));
    }

    [Fact]
    public async Task Term_licence_needs_an_end_date_and_lifetime_must_not_have_one()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var text = await RequestText(install);
        Assert.False(vendor.Issuer.Issue(text, vendor.Options(LicenseTypes.Term), vendor.Signer, "t").Issued);
        Assert.False(vendor.Issuer.Issue(text, vendor.Options(LicenseTypes.Lifetime, vendor.Time.GetUtcNow().AddDays(5)), vendor.Signer, "t").Issued);
    }

    [Fact]
    public async Task Warnings_require_an_operator_note_that_reaches_the_audit_log()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        install.Signals.Virtualization = "vmware";                            // virtualisation is a warning (policy C5)
        var text = await RequestText(install);
        Assert.False(vendor.Issuer.Issue(text, vendor.Options(), vendor.Signer, "t").Issued);
        var ok = vendor.Issuer.Issue(text, vendor.Options(note: "VM approved by owner"), vendor.Signer, "t");
        Assert.True(ok.Issued);
        Assert.Contains("VM approved by owner", vendor.Ledger.Licences().Single().Note);
    }

    [Fact]
    public async Task A_second_install_with_the_same_hardware_is_flagged_as_a_possible_clone()
    {
        using var vendor = new VendorSide();
        using var first = new CustomerInstall(vendor.Trusted);
        vendor.Issue(await RequestText(first));
        using var clone = new CustomerInstall(vendor.Trusted);                // same fake hardware, new Install ID
        var report = vendor.Validator.Validate(await RequestText(clone), vendor.Time.GetUtcNow(), "CUST-0001");
        Assert.Contains(report.Items, i => i.Name == "clone_flags" && i.Status == CheckStatus.Warn);
    }

    [Fact]
    public async Task A_counter_behind_the_ledger_is_flagged()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        await install.Manager.ApplyLicenceAsync(System.Text.Encoding.UTF8.GetBytes(vendor.Issue(await RequestText(install))));
        var snapshotDb = install.Db.Content;
        var snapshotFile = await File.ReadAllTextAsync(Path.Combine(install.Dir, "install.seal"));

        for (var n = 0; n < 5; n++) { install.Rebuild(); await install.Manager.CheckAsync(CheckReason.Startup); }
        vendor.Issue(await RequestText(install));                             // the ledger now knows the high counter

        install.Db.Content = snapshotDb;                                      // a full image restore: both stores go back together
        await File.WriteAllTextAsync(Path.Combine(install.Dir, "install.seal"), snapshotFile);
        install.Rebuild();

        var flagged = vendor.Validator.Validate(await RequestText(install), vendor.Time.GetUtcNow());
        Assert.Contains(flagged.Items, i => i.Name == "witness" && i.Status == CheckStatus.Warn);
    }

    [Fact]
    public async Task A_test_installation_of_a_client_is_no_transfer_and_leaves_the_licence_of_its_server()
    {
        using var vendor = new VendorSide(transferCap: 0);
        using var install = new CustomerInstall(vendor.Trusted);
        await install.Manager.ApplyLicenceAsync(System.Text.Encoding.UTF8.GetBytes(vendor.Issue(await RequestText(install))));
        install.Signals = FakeSignals.OtherMachine();                         // the copy of the server on another machine
        install.Rebuild();
        var text = await RequestText(install);
        Assert.Contains(vendor.Validator.Validate(text, vendor.Time.GetUtcNow()).Items, i => i is { Name: "transfer_cap", Status: CheckStatus.Warn });

        vendor.Issue(text, vendor.Options() with { Test = true });
        Assert.Equal([("active", false, 0), ("active", true, 0)], vendor.Ledger.Licences().Select(l => (l.Status, l.Test, l.TransferCount)));
    }

    [Fact]
    public async Task The_page_begins_with_the_last_licence_and_a_new_client_gets_the_next_number()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var text = await RequestText(install);
        LicenceForm Form()
        {
            var request = vendor.Validator.Validate(text, vendor.Time.GetUtcNow()).Payload!;
            return LicenceForm.For(request, vendor.Ledger.LastOf(request), null);
        }
        var form = Form();
        Assert.Equal(("", true, "physical"), (form.CustomerRef, form.AllModules, form.Deployment.Single()));
        Assert.Throws<FormatException>(() => form.ToOptions(vendor.Time.GetUtcNow()));

        var client = vendor.Ledger.ClientNamed("Another Example Co", "tester", vendor.Time.GetUtcNow());
        Assert.Equal((client, "CUST-0002"), (vendor.Ledger.ClientNamed("another example co ", "tester", vendor.Time.GetUtcNow()), client.CustomerRef));
        (form.CustomerRef, form.AllModules) = (client.CustomerRef, false);
        form.Modules.Add("supply");
        vendor.Issue(text, form.ToOptions(vendor.Time.GetUtcNow()));

        form = Form();
        Assert.Equal(("CUST-0002", false, "supply"), (form.CustomerRef, form.AllModules, form.Modules.Single()));
        Assert.Contains(ModuleName.All, m => m is { Name: "supply", Title.Length: > 0 });
    }

    [Fact]
    public async Task Revoke_marks_the_licence_and_audits_it()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        vendor.Issue(await RequestText(install));
        vendor.Issuer.Revoke("LIC-000001", "non-payment", "tester");
        Assert.Equal("revoked", vendor.Ledger.GetLicence("LIC-000001")!.Status);
        Assert.Contains(vendor.Ledger.AuditLog(), a => a.Action == "revoke");
        Assert.Throws<ArgumentException>(() => vendor.Issuer.Revoke("LIC-000001", " ", "tester"));
    }

    [Fact]
    public async Task Importing_an_earlier_licence_needs_a_valid_signature_and_a_known_customer()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        var licence = vendor.Issue(await RequestText(install));

        using var fresh = new VendorSide();                                   // a new ledger that never saw this licence
        // fresh has a different key: the licence does not verify there.
        Assert.False(fresh.Issuer.Import(licence, "CUST-0001", fresh.Trusted, "tester").Ok);
        // The original key set verifies it.
        var (ok, message) = fresh.Issuer.Import(licence, "CUST-0001", vendor.Trusted, "tester");
        Assert.True(ok, message);
        Assert.True(fresh.Issuer.Import(licence, "CUST-0001", vendor.Trusted, "tester").Ok == false);   // already imported
        Assert.False(fresh.Issuer.Import(ActivationFlowTests.FlipSignature(licence), "CUST-0001", vendor.Trusted, "tester").Ok);
        Assert.True(fresh.Ledger.GetLicence("LIC-000001")!.Imported);
        Assert.Contains(fresh.Ledger.AuditLog(), a => a.Action == "import");
    }

    [Fact]
    public async Task Audit_chain_detects_a_deleted_or_edited_entry()
    {
        using var vendor = new VendorSide();
        for (var n = 0; n < 3; n++)
        {
            using var install = new CustomerInstall(vendor.Trusted) { Signals = SignalsFor(n) };
            vendor.Issue(await RequestText(install));
        }
        Assert.True(vendor.Ledger.VerifyAuditChain());
        using (var c = vendor.Ledger.Open())
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "UPDATE audit SET subject='forged' WHERE seq=2"; cmd.ExecuteNonQuery(); }
        Assert.True(vendor.Ledger.VerifyAuditChain());                        // 'subject' is not hashed, data_hash is
        using (var c = vendor.Ledger.Open())
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "DELETE FROM audit WHERE seq=2"; cmd.ExecuteNonQuery(); }
        Assert.False(vendor.Ledger.VerifyAuditChain());
    }

    [Fact]
    public void Private_key_is_stored_encrypted_and_a_wrong_passphrase_fails()
    {
        using var vendor = new VendorSide();
        var file = Directory.GetFiles(Path.Combine(vendor.Dir, "keys")).Single();
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("PRIVATE", text);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => vendor.Keys.Unlock("vend-TEST0001", "a-wrong-passphrase!!"));
        Assert.Throws<ArgumentException>(() => vendor.Keys.Generate("vend-TEST0002", "short", DateTimeOffset.UtcNow));
        Assert.Throws<InvalidOperationException>(() => vendor.Keys.Generate("vend-TEST0001", "test-passphrase-not-a-secret", DateTimeOffset.UtcNow));
        Assert.Contains("public_key", vendor.Keys.ExportTrustedKeys());
    }

    [Fact]
    public void An_update_key_is_written_where_the_owner_says_and_never_opens_as_a_licence_key()
    {
        const string passphrase = "test-passphrase-not-a-secret";
        using var vendor = new VendorSide();
        var folder = Path.Combine(vendor.Dir, "stick");
        var made = VendorKeyStore.MakeUpdateKey(folder, "update-1", passphrase, vendor.Time.GetUtcNow());
        var file = VendorKeyStore.UpdateKeyFile(folder, "update-1");
        using (var signer = VendorKeyStore.UnlockFile(file, passphrase, KeyPurpose.Update)) Assert.Equal(made.PublicKey, signer.PublicKey);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => VendorKeyStore.UnlockFile(file, passphrase, KeyPurpose.Licence));
        var licenceKey = Directory.GetFiles(Path.Combine(vendor.Dir, "keys")).Single();
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => VendorKeyStore.UnlockFile(licenceKey, passphrase, KeyPurpose.Update));
        Assert.Throws<InvalidOperationException>(() => VendorKeyStore.MakeUpdateKey(folder, "update-1", passphrase, vendor.Time.GetUtcNow()));
        Assert.Equal($$"""{"key_id":"update-1","public_key":"{{made.PublicKey}}"}""", VendorKeyStore.PublicLine(new(made.KeyId, made.PublicKey)));
    }

    [Fact]
    public async Task The_exports_list_the_ledger_and_a_text_that_looks_like_a_formula_stays_text()
    {
        using var vendor = new VendorSide();
        using var install = new CustomerInstall(vendor.Trusted);
        vendor.Issue(await RequestText(install));
        vendor.Issuer.Change("LIC-000001", "CUST-0001", "=1+1", "tester");
        var csv = LedgerExport.ToCsv(vendor.Ledger.Licences());
        Assert.StartsWith("issue_seq,licence_id", csv);
        Assert.Contains("LIC-000001", csv);

        using var book = new ClosedXML.Excel.XLWorkbook(new MemoryStream(LedgerExport.ToExcel(vendor.Ledger.Licences())));
        var row = book.Worksheet(1).Row(2);
        Assert.Equal(("LIC-000001", "=1+1"), (row.Cell(2).GetString(), row.LastCellUsed()!.GetString()));
        Assert.False(row.LastCellUsed()!.HasFormula);
    }

    [Fact]
    public async Task A_zip_brings_each_right_licence_to_the_customer_it_names_and_an_entry_is_changed_with_its_audit_line()
    {
        using var vendor = new VendorSide();
        using var fresh = new VendorSide();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            for (var n = 0; n < 3; n++)
            {
                using var install = new CustomerInstall(vendor.Trusted) { Signals = SignalsFor(n) };
                var licence = vendor.Issue(await RequestText(install));
                using var writer = new StreamWriter(archive.CreateEntry($"old/{n}.pemslic").Open());
                writer.Write(n == 1 ? ActivationFlowTests.FlipSignature(licence) : licence);
            }
        zip.Position = 0;
        var results = fresh.Issuer.ImportFile("licences.zip", zip, null, vendor.Trusted, "tester");
        Assert.Equal([true, false, true], results.Select(r => r.Ok));
        Assert.Equal(["LIC-000001", "LIC-000003"], fresh.Ledger.Licences("CUST-0001").Select(l => l.LicenceId));

        fresh.AddCustomer("CUST-0002", "Another Example Co");
        fresh.Issuer.Change("LIC-000003", "CUST-0002", "moved", "tester");
        Assert.Equal("moved", fresh.Ledger.Licences("CUST-0002").Single().Note);
        Assert.Contains("before=customer CUST-0001", fresh.Ledger.AuditLog().Last().Detail);
        Assert.Throws<InvalidOperationException>(() => fresh.Issuer.Change("LIC-000003", "CUST-9999", null, "tester"));
        Assert.True(fresh.Ledger.VerifyAuditChain());
    }

    private static FakeSignals SignalsFor(int n)
    {
        var s = FakeSignals.OtherMachine();
        s.Values[PEMS.Licensing.Fingerprint.SignalCatalog.SmbiosUuid] = $"aaaaaaaa-bbbb-cccc-dddd-{n:000000000000}";
        s.Values[PEMS.Licensing.Fingerprint.SignalCatalog.BoardSerial] = $"FAKE-BOARD-{n}";
        return s;
    }
}
