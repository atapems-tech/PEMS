using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1290 (E2 IA4a): the pure template and error-report builders of the staged import (parity item 26: the template with an example row of
/// old strategy import, the error report). Synthetic profiles only.</summary>
public sealed partial class StagedImportFilesTests
{
    private static XLWorkbook Open(byte[] bytes) => new(new MemoryStream(bytes));

    private static JsonObject Profile(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void The_template_has_the_profile_headers_and_its_example_row()
    {
        var p = Profile("""
            { "model": "desk.ticket", "mappingVersion": "ticket-v1",
              "sheets": { "mode": "named", "name": "Tickets" },
              "columns": { "code": ["Ticket No", "Code"], "title": ["Title"], "priority": 4 },
              "template": { "example": { "code": "TK-001", "title": "Printer is down", "priority": 2 } } }
            """);

        var bytes = StagedImportFiles.Template(p);

        Assert.NotNull(bytes);
        using var wb = Open(bytes!);
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal("Tickets", ws.Name);
        Assert.Equal("Ticket No", ws.Cell(1, 1).GetString());   // the first alias is the header to fill
        Assert.Equal("Title", ws.Cell(1, 2).GetString());
        Assert.Equal("", ws.Cell(1, 3).GetString());            // the free column before a positional one stays empty
        Assert.Equal("priority", ws.Cell(1, 4).GetString());    // a column by position is named after its field
        Assert.Equal("TK-001", ws.Cell(2, 1).GetString());
        Assert.Equal("Printer is down", ws.Cell(2, 2).GetString());
        Assert.Equal("2", ws.Cell(2, 4).GetString());
        Assert.True(ws.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(2, ws.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void The_avl_profile_template_has_its_source_headers_in_order()
    {
        var p = PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", "avl-import-stage")!["payload"]!["parameters"]!.AsObject();

        var headers = StagedImportFiles.Columns(p).Select(c => c.Header).ToList();
        Assert.Equal(new[] { "Discipline", "EquipmentGroupCode", "EquipmentGroupName", "CompanyName", "Origin", "BrandModel", "ApprovalStatus", "ExpiryDate", "SourcePage", "SourceRow", "Notes" }, headers);

        using var wb = Open(StagedImportFiles.Template(p)!);
        var ws = wb.Worksheets.First();
        Assert.Equal("Discipline", ws.Cell(1, 1).GetString());
        Assert.Equal("Notes", ws.Cell(1, 11).GetString());
        Assert.Equal(1, ws.LastRowUsed()!.RowNumber());          // no example given: the header row only
    }

    [Theory]
    [InlineData("""{ "header": { "row": 3 } }""", 3)]
    [InlineData("""{ "header": { "detect": { "scan": 6, "keys": ["code"] } } }""", 1)]
    public void The_template_puts_the_header_on_the_row_the_profile_reads(string extra, int headerRow)
    {
        var p = Profile("""{ "model": "desk.ticket", "columns": { "code": ["Code"] }, "template": { "example": { "code": "TK-9" } } }""");
        foreach (var (k, v) in Profile(extra)) p[k] = v?.DeepClone();

        using var wb = Open(StagedImportFiles.Template(p)!);
        var ws = wb.Worksheets.First();
        Assert.Equal("Code", ws.Cell(headerRow, 1).GetString());
        Assert.Equal("TK-9", ws.Cell(headerRow + 1, 1).GetString());
    }

    [Theory]
    [InlineData("""{ "model": "desk.ticket" }""")]
    [InlineData("""{ "model": "desk.ticket", "columns": {} }""")]
    [InlineData("""{ "model": "desk.ticket", "columns": { "code": [] } }""")]
    public void A_profile_without_usable_columns_has_no_template(string json)
    {
        Assert.Null(StagedImportFiles.Template(Profile(json)));
    }

    [Theory]
    [InlineData("en", "Row", "Status", "Message", "Invalid", "code: required", false)]
    [InlineData("fa", "ردیف", "وضعیت", "پیام", "نامعتبر", "code: الزامی است", true)]
    public void The_error_report_lists_the_rejected_rows_with_their_messages_in_the_culture(
        string culture, string rowHeader, string statusHeader, string messageHeader, string invalid, string required, bool rtl)
    {
        var rows = new[]
        {
            Staged(2, "TK-001 Printer", "Valid", "Include", null),
            Staged(3, "TK-002", "Invalid", "Exclude", "code: required;\npriority: invalid value 'high'", "code: الزامی است;\npriority: مقدار 'high' معتبر نیست"),
            Staged(4, "TK-003", "DuplicateInFile", "Exclude", null),
        }.Select(StagedImportFiles.ReportRow.FromStaged);

        using var wb = Open(StagedImportFiles.ErrorReport(rows, CultureInfo.GetCultureInfo(culture)));
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal(rtl, ws.RightToLeft);
        Assert.Equal(rowHeader, ws.Cell(1, 1).GetString());
        Assert.Equal(statusHeader, ws.Cell(1, 3).GetString());
        Assert.Equal(messageHeader, ws.Cell(1, 4).GetString());

        // The included row without a message is not reported; the invalid row gives one line per message; the excluded duplicate one line.
        Assert.Equal(4, ws.LastRowUsed()!.RowNumber());
        Assert.Equal(3, ws.Cell(2, 1).GetValue<int>());
        Assert.Equal("TK-002", ws.Cell(2, 2).GetString());
        Assert.Equal(invalid, ws.Cell(2, 3).GetString());
        Assert.Equal(required, ws.Cell(2, 4).GetString());
        Assert.Equal(3, ws.Cell(3, 1).GetValue<int>());
        Assert.Contains("'high'", ws.Cell(3, 4).GetString());
        Assert.Equal(4, ws.Cell(4, 1).GetValue<int>());
        Assert.Equal("", ws.Cell(4, 4).GetString());
    }

    [Fact]
    public void The_error_report_keeps_a_translated_message_and_an_unknown_status_as_given()
    {
        var row = new StagedImportFiles.ReportRow(7, "Sheet A", "SO-7", "Held", Included: false,
            [TranslatableText.Of(("en", "The order is already assigned."), ("fa", "این سفارش قبلاً تخصیص یافته است."))]);

        using var fa = Open(StagedImportFiles.ErrorReport([row], CultureInfo.GetCultureInfo("fa")));
        var ws = fa.Worksheets.First();
        Assert.Equal("Sheet A", ws.Cell(2, 2).GetString());        // a sheet column is added when any row has a sheet
        Assert.Equal("SO-7", ws.Cell(2, 3).GetString());
        Assert.Equal("Held", ws.Cell(2, 4).GetString());
        Assert.Equal("این سفارش قبلاً تخصیص یافته است.", ws.Cell(2, 5).GetString());
    }

    /// <summary>SCRUM-1469: a message may hold "; "; the status is what the stage found, not the code word of the profile.</summary>
    [Fact]
    public void The_error_report_keeps_a_message_whole_and_says_the_outcome_in_words()
    {
        var staged = Staged(2, "TK-1", "ConflictPoint", "Exclude", "More than one fits; name one.", "بیش از یکی جور است؛ یکی را نام ببرید.");
        staged["resolved-json"] = """{ "outcome": "Ambiguous" }""";
        var old = Staged(3, "TK-2", "Invalid", "Exclude", "code: required; name: required", "code: الزامی است; name: الزامی است");

        using var wb = Open(StagedImportFiles.ErrorReport(new[] { staged, old }.Select(StagedImportFiles.ReportRow.FromStaged), CultureInfo.GetCultureInfo("fa")));
        var ws = wb.Worksheets.First();
        Assert.Equal("بیش از یک مورد منطبق", ws.Cell(2, 3).GetString());
        Assert.Equal("بیش از یکی جور است؛ یکی را نام ببرید.", ws.Cell(2, 4).GetString());
        Assert.Equal(["code: الزامی است", "name: الزامی است"], new[] { ws.Cell(3, 4).GetString(), ws.Cell(4, 4).GetString() });
        Assert.Equal(4, ws.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void An_error_report_with_nothing_rejected_has_the_header_only()
    {
        var rows = new[] { Staged(2, "TK-1", "Valid", "Include", null) }.Select(StagedImportFiles.ReportRow.FromStaged);
        using var wb = Open(StagedImportFiles.ErrorReport(rows, CultureInfo.GetCultureInfo("en")));
        Assert.Equal(1, wb.Worksheets.First().LastRowUsed()!.RowNumber());
    }

    /// <summary>The builder reads only fields the shipped model of the staged rows has.</summary>
    [Fact]
    public void The_error_report_reads_only_fields_the_staged_import_row_has_today()
    {
        var json = PEMS.Tests.TestSupport.ShippedDefinitions.Load("model", "core.staged-import-row")["payload"]!.ToJsonString();
        var staged = new StagedImportTable(ModelRecords.Parse("core", "staged-import-row", json));
        Assert.All(StagedImportFiles.ReportRow.StagedFields, f => Assert.True(staged.Has(f), f));
    }

    private static Dictionary<string, object?> Staged(int rowNumber, string title, string classification, string decision, string? errors, string? persian = null) => new(StringComparer.Ordinal)
    {
        ["row-number"] = rowNumber, ["preview-title"] = title, ["identity-key"] = title.ToLowerInvariant(),
        ["classification"] = classification, ["decision"] = decision, ["validation-errors"] = errors, ["validation-errors-fa"] = persian,
    };
}

internal static class StagedImportFilesJson
{
    /// <summary>Every string value of a property named <paramref name="property"/>, anywhere in the tree.</summary>
    public static IEnumerable<string> DescendantsNamed(this JsonNode node, string property)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (k == property && v is JsonValue jv && jv.TryGetValue<string>(out var s)) yield return s;
                    if (v is not null) foreach (var d in v.DescendantsNamed(property)) yield return d;
                }
                break;
            case JsonArray a:
                foreach (var v in a) if (v is not null) foreach (var d in v.DescendantsNamed(property)) yield return d;
                break;
        }
    }
}

public sealed partial class StagedImportFilesTests
{

    // ---- SCRUM-1305 (IA4b): the record.import.template handler (the error report handler reads SQL: StagedImportSqlTests) ----

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
    }

    private sealed class Grants(string permission) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? p, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(p is null || (p == permission && roles.Contains("Importer")));
    }

    private static ServiceProvider Services() => new ServiceCollection()
        .AddSingleton<IDefinitionStore>(new Store(
            new PublishedDefinition("model", "desk.ticket", "core", 1, """
                { "permissions": { "create": "Desk.Create" },
                  "fields": [ { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
                              { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } } ] }
                """, "h-type"),
            new PublishedDefinition("action", "desk-ticket-stage", "core", 1, """
                { "kind": "handler", "handler": "record.import.stage",
                  "parameters": { "model": "desk.ticket", "mappingVersion": "v1", "columns": { "code": ["Ticket No"], "title": ["Title"] },
                                  "template": { "example": { "code": "TK-001", "title": "Printer is down" } }, "permissions": { "stage": "Desk.Import" } } }
                """, "h-stage")))
        .AddSingleton<IDefinitionAccess>(new Grants("Desk.Import"))
        .AddScoped<RecordModelRegistry>()
        .BuildServiceProvider();

    private static ActionInvocation Call(string parameters, params string[] roles)
        => new(new Dictionary<string, string?>(), "en", roles, "tester", Profile(parameters));

    [Fact]
    public async Task The_template_action_downloads_the_template_of_the_profile_it_names()
    {
        using var services = Services();
        var action = new StagedImportTemplateAction(services.GetRequiredService<IServiceScopeFactory>());
        var call = Call("""{ "model": "desk.ticket", "profile": "desk-ticket-stage" }""", "Importer");

        Assert.True(await action.MayAsync(call, CancellationToken.None));
        var outcome = await action.ExecuteAsync(call, CancellationToken.None);

        Assert.True(outcome.Ok);
        Assert.Equal("desk-ticket-stage-template.xlsx", outcome.File!.FileName);
        Assert.Equal(StagedImportTemplateAction.XlsxType, outcome.File.ContentType);
        using var wb = Open(outcome.File.Bytes);
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal(["Ticket No", "Title"], new[] { ws.Cell(1, 1).GetString(), ws.Cell(1, 2).GetString() });
        Assert.Equal(["TK-001", "Printer is down"], new[] { ws.Cell(2, 1).GetString(), ws.Cell(2, 2).GetString() });
    }

    [Fact]
    public async Task The_template_action_refuses_a_missing_profile_and_a_user_without_the_right_to_stage()
    {
        using var services = Services();
        var action = new StagedImportTemplateAction(services.GetRequiredService<IServiceScopeFactory>());

        var missing = await action.ExecuteAsync(Call("""{ "model": "desk.ticket", "profile": "desk-other-stage" }""", "Importer"), CancellationToken.None);
        Assert.Equal("The import profile is not available.", missing.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));

        var clerk = Call("""{ "model": "desk.ticket", "profile": "desk-ticket-stage" }""", "Clerk");
        Assert.False(await action.MayAsync(clerk, CancellationToken.None));
        Assert.False((await action.ExecuteAsync(clerk, CancellationToken.None)).Ok);
        // without a profile its own columns are the profile, and the target's create right applies (the importer does not have Desk.Create)
        Assert.False(await action.MayAsync(Call("""{ "model": "desk.ticket", "columns": { "code": ["Code"] } }""", "Importer"), CancellationToken.None));
    }

    [Fact]
    public void The_template_and_errors_actions_validate_their_parameters()
    {
        Assert.Empty(new StagedImportTemplateAction(null!).ValidateParameters(Profile("""{ "model": "desk.ticket", "profile": "desk-ticket-stage" }""")));
        Assert.Contains(new StagedImportTemplateAction(null!).ValidateParameters(Profile("""{ "model": "desk.ticket" }""")), e => e.Pointer == "/columns");
        Assert.Empty(new StagedImportErrorsAction(null!).ValidateParameters(Profile("""{ "model": "desk.ticket", "profile": "desk-ticket-stage" }""")));
        Assert.Contains(new StagedImportErrorsAction(null!).ValidateParameters(Profile("""{ "model": "desk.ticket", "redirect": "/p/x" }""")), e => e.Pointer == "/redirect");
    }

    // ---- SCRUM-1250 (use train 1): a template of its own columns with no model (the strategy import); the action definition's own permission decides ----

    [Fact]
    public async Task A_template_without_a_record_type_downloads_its_own_columns_and_example_under_its_file_name()
    {
        using var services = Services();
        var action = new StagedImportTemplateAction(services.GetRequiredService<IServiceScopeFactory>());
        var call = Call("""{ "columns": { "Tag": "tag", "StrategyId": "strategyId" }, "sheets": { "name": "Export" }, "template": { "example": { "tag": "80-P-101A", "strategyId": "" } }, "fileName": "rcm-assignments-template" }""", "Clerk");

        Assert.True(await action.MayAsync(call, CancellationToken.None));
        var outcome = await action.ExecuteAsync(call, CancellationToken.None);

        Assert.True(outcome.Ok);
        Assert.Equal("rcm-assignments-template.xlsx", outcome.File!.FileName);
        Assert.Equal(StagedImportTemplateAction.XlsxType, outcome.File.ContentType);
        using var wb = Open(outcome.File.Bytes);
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal("Export", ws.Name);
        Assert.Equal(["Tag", "StrategyId"], new[] { ws.Cell(1, 1).GetString(), ws.Cell(1, 2).GetString() });
        Assert.Equal(["80-P-101A", ""], new[] { ws.Cell(2, 1).GetString(), ws.Cell(2, 2).GetString() });
    }

    [Fact]
    public void A_template_without_a_record_type_needs_its_columns_and_a_plain_file_name_and_a_profile_still_needs_its_record_type()
    {
        var action = new StagedImportTemplateAction(null!);
        Assert.Empty(action.ValidateParameters(Profile("""{ "columns": { "Tag": "tag" }, "fileName": "rcm-template" }""")));
        Assert.Contains(action.ValidateParameters(Profile("""{ "fileName": "rcm-template" }""")), e => e.Pointer == "/columns");
        Assert.Contains(action.ValidateParameters(Profile("""{ "columns": { "Tag": "tag" }, "fileName": "../x.xlsx" }""")), e => e.Pointer == "/fileName");
        Assert.Contains(action.ValidateParameters(Profile("""{ "profile": "desk-ticket-stage" }""")), e => e.Pointer == "/model");
    }

    // SCRUM-1250 (use train 1): a stored definition does not keep the order of the keys of columns; template.order fixes the order of the template
    [Fact]
    public void The_template_follows_template_order_whatever_the_order_of_the_columns()
    {
        var p = Profile("""{ "columns": { "Alpha": "alpha", "Beta": "beta", "Gamma": "gamma" }, "template": { "order": ["gamma", "alpha", "beta"], "example": { "gamma": "g" } } }""");

        using var wb = Open(StagedImportFiles.Template(p)!);
        var ws = wb.Worksheets.First();
        Assert.Equal(new[] { "Gamma", "Alpha", "Beta" }, new[] { ws.Cell(1, 1).GetString(), ws.Cell(1, 2).GetString(), ws.Cell(1, 3).GetString() });
        Assert.Equal("g", ws.Cell(2, 1).GetString());
    }
}
