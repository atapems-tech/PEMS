using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e07): the phase access of a model (RecordPhaseAccess.cs) over a made-up model: a desk ticket on the table of the projects. The check of the definition, the phase of
/// a record, the decision, the log row, the denial, the flags of the page, the setting and the steps that ask it, and the columns of a grid. The shipped work order is in
/// WorkOrderPhaseAccessShippedTests.
/// </summary>
public sealed class RecordPhaseAccessTests
{
    private const string Model = "desk.ticket";

    private const string Ticket = """
        { "adopt": { "entity": "Project", "columns": { "title": "ProjectName", "status": "Status" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "status", "type": "text", "title": { "fa": "وضعیت", "en": "Status" } } ],
          "phaseAccess": {
            "status": "status",
            "stage": { "instanceKey": "Desk|TicketLife|{id}" },
            "phases": [
              { "key": "Draft", "title": { "fa": "پیش‌نویس", "en": "Draft" }, "status": "New", "default": true },
              { "key": "Working", "title": { "fa": "در دست کار", "en": "In work" }, "stage": "In work", "status": "Open" },
              { "key": "Ready", "title": { "fa": "آماده", "en": "Ready" }, "stageStartsWith": "Ready" },
              { "key": "Checked", "title": { "fa": "بررسی‌شده", "en": "Checked" }, "stage": "Checked" },
              { "key": "Done", "title": { "fa": "پایان‌یافته", "en": "Done" }, "status": "Done", "final": true } ],
            "parts": {
              "Lines": { "title": { "fa": "ردیف‌ها", "en": "Lines" }, "permission": "Desk.Edit", "default": "read", "access": { "Draft": "edit", "Checked": "correct" } },
              "Hours": { "title": { "fa": "ساعت‌ها", "en": "Hours" }, "permission": "Desk.Log", "default": "hidden", "access": { "Working": "edit", "Done": "read" } } },
            "correct": { "permission": "Desk.Correct" },
            "flags": { "canReopen": { "phases": ["Done"], "permission": "Desk.Reopen" } },
            "messages": {
              "hidden": { "code": "PartHidden", "text": { "fa": "«{part}» در «{phase}» نیست.", "en": "{part} is not there ({phase})." } },
              "final": { "code": "TicketDone", "text": { "fa": "تیکت {phase} است.", "en": "The ticket is {phase}; {part} is read only." } },
              "read": { "code": "PartReadOnly", "text": { "fa": "{part} فقط‌خواندنی است.", "en": "{part} is read only at {phase}." } },
              "permission": { "code": "NoRight", "text": { "fa": "مجوز {permission} لازم است.", "en": "{permission} is needed." } },
              "correctPermission": { "code": "NoCorrection", "text": { "fa": "برای اصلاح {permission} لازم است.", "en": "{permission} is needed to correct." } },
              "reason": { "code": "NoReason", "text": { "fa": "دلیل لازم است.", "en": "Give a reason." } },
              "missing": { "code": "NoTicket", "text": { "fa": "تیکت یافت نشد.", "en": "No such ticket." } },
              "noRecord": { "code": "NotNamed", "text": { "fa": "تیکت مشخص نیست.", "en": "No ticket is named." } } },
            "log": { "entity": "WorkOrderChangeLog", "map": { "WorkOrderId": "recordId", "Section": "part", "Action": "action", "RecordRef": "recordRef", "Outcome": "outcome", "Code": "code",
              "WorkOrderStatus": "status", "WorkflowStage": "stage", "ChangedByEmployeeId": "employeeId", "ChangedByUserId": "userId", "ChangedByUserName": "userName", "ChangedDate": "now",
              "Reason": "reason", "BeforeValue": "before", "AfterValue": "after", "IsSecurityEvent": "security", "IpAddress": "ip" } },
            "denial": { "resource": "Ticket", "action": "Change:{part}.{action}", "reason": "A {phase} ticket ({code})." } } }
        """;

    private static readonly EntityCatalog Catalog = new EntityCatalog().Add<Project>("ProjectId", b => b.Read("Desk.Read").Readable("ProjectCode", "ProjectName", "Status", "IsActive", "CreatedDate"));

    private static JsonObject Payload(Action<JsonObject>? change = null)
    {
        var root = JsonNode.Parse(Ticket)!.AsObject();
        change?.Invoke(root["phaseAccess"]!.AsObject());
        return root;
    }

    private static RecordPhaseAccess Access(Action<JsonObject>? change = null) => RecordPhaseAccess.Parse(Payload(change)["phaseAccess"])!;

    private static RecordTypeRegistry Types(JsonObject? payload = null)
        => new(new StubDefinitionStore(new PublishedDefinition("model", Model, "core", 1, (payload ?? Payload()).ToJsonString(), "h1", """{ "en": "Ticket", "fa": "تیکت" }""")));

    /// <summary>The permissions the user holds (Resource.Action), and the denials that were recorded.</summary>
    private sealed class Rights(params string[] held) : IAccessControlService
    {
        public List<string> Denials { get; } = [];

        public Task<AccessDecision> AuthorizeAsync(AccessControlRequest request) => throw new NotSupportedException();

        public Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName)
            => Task.FromResult(new AccessDecision { Allowed = roles.Contains("Clerk") && held.Contains(resourceName + "." + actionName) });

        public Task RecordDenialAsync(int? userId, string resourceName, string actionName, string? resourceId, string? ipAddress, AccessDecisionReason reason, string detail)
        {
            Denials.Add($"{userId}|{resourceName}|{actionName}|{resourceId}|{ipAddress}|{reason}|{detail}");
            return Task.CompletedTask;
        }
    }

    private static readonly PhaseCaller Clerk = new(7, "ana", 70, ["Clerk"], "10.1.1.1");

    private static PEMSDbContext Db(params (int Id, string Status)[] tickets)
    {
        var db = PemsDbContextFactory.CreateInMemory("phase-" + Guid.NewGuid());
        foreach (var (id, status) in tickets) db.Projects.Add(new Project { ProjectId = id, ProjectCode = "T-" + id, ProjectName = "Ticket " + id, Status = status, IsActive = true });
        db.SaveChanges();
        return db;
    }

    private static void Stage(PEMSDbContext db, int id, string? stage, DateTime started)
    {
        db.WorkflowInstances.Add(new WorkflowInstance
        {
            Module = "Desk", BusinessObjectType = "TicketLife", BusinessObjectId = id, EntityKey = "Desk|TicketLife|" + id, StartDate = started,
            CurrentStage = stage is null ? null : new WorkflowStage { Name = stage },
        });
        db.SaveChanges();
    }

    private static RecordPhaseAccessService Service(PEMSDbContext db, Rights rights, JsonObject? payload = null) => new(db, rights, Types(payload), Catalog);

    // ---- the definition

    private static IReadOnlyList<DefinitionFieldError> Check(JsonObject payload) => new ModelDefinitionKind(Catalog).Validate(payload.ToJsonString(), new DefinitionLimits());

    [Fact]
    public void A_model_with_phase_access_is_valid_and_is_read_as_it_is_written()
    {
        Assert.Empty(Check(Payload()));
        var type = ModelRecords.Parse("desk", "ticket", Payload());
        var access = type.PhaseAccess!;
        Assert.Equal(["Draft", "Working", "Ready", "Checked", "Done"], access.Phases.Select(p => p.Key));
        Assert.Equal(["Lines", "Hours"], access.Parts.Keys);
        Assert.Equal(("status", "Desk|TicketLife|{id}", "Desk.Correct"), (access.Status, access.InstanceKey, access.CorrectPermission));
        Assert.Equal(typeof(WorkOrderChangeLog), access.Log!.Entity);
        Assert.Equal("Ticket", access.Denial!.Resource);
        Assert.Equal(PhaseLevel.Edit, access.Parts["Lines"].In("Draft"));
        Assert.Equal(PhaseLevel.Read, access.Parts["Lines"].In("Ready"));      // the default of the part
        Assert.Equal(PhaseLevel.Hidden, access.Parts["Hours"].In("Draft"));
    }

    [Fact]
    public void A_model_without_phase_access_has_none()
    {
        var payload = Payload();
        payload.Remove("phaseAccess");
        Assert.Empty(Check(payload));
        Assert.Null(ModelRecords.Parse("desk", "ticket", payload).PhaseAccess);
    }

    [Fact]
    public void The_stage_the_correction_the_flags_the_log_and_the_denial_are_optional()
        => Assert.Empty(Check(Payload(p =>
        {
            foreach (var name in new[] { "stage", "correct", "flags", "log", "denial" }) p.Remove(name);
            var phases = p["phases"]!.AsArray();
            phases[1]!.AsObject().Remove("stage");
            phases.RemoveAt(3); phases.RemoveAt(2);      // the two phases that only a stage names
            p["parts"]!["Lines"]!["access"]!.AsObject().Remove("Checked");
        })));

    public static TheoryData<string, string, string, string> Mistakes => new()
    {
        // the path of the changed value, the new value (JSON; "-" removes it), the pointer and the code of the error
        { "colour", "1", "/phaseAccess/colour", "unknown-property" },
        { "status", "\"nothing\"", "/phaseAccess/status", "unknown-field" },
        { "stage", "\"x\"", "/phaseAccess/stage", "wrong-type" },
        { "stage/instanceKey", "\"Desk|TicketLife\"", "/phaseAccess/stage/instanceKey", "required" },
        { "stage/instanceKey", "\"Desk|{id}|{name}\"", "/phaseAccess/stage/instanceKey", "unknown-placeholder" },
        { "stage/more", "1", "/phaseAccess/stage/more", "unknown-property" },
        { "phases", "[]", "/phaseAccess/phases", "required" },
        { "phases/0/default", "-", "/phaseAccess/phases", "required" },
        { "phases/1/default", "true", "/phaseAccess/phases", "required" },
        { "phases/1/default", "\"yes\"", "/phaseAccess/phases/1/default", "wrong-type" },
        { "phases/1/key", "\"Draft\"", "/phaseAccess/phases/1/key", "duplicate" },
        { "phases/1/key", "\"In work\"", "/phaseAccess/phases/1/key", "invalid-name" },
        { "phases/1/title", "{ \"en\": \"In work\" }", "/phaseAccess/phases/1/title", "missing-translation" },
        { "phases/1/status", "\"New\"", "/phaseAccess/phases/1/status", "duplicate" },
        { "phases/3/stage", "-", "/phaseAccess/phases/3", "unreachable" },
        { "phases/4/status", "-", "/phaseAccess/phases/4/status", "required" },
        { "phases/4/colour", "1", "/phaseAccess/phases/4/colour", "unknown-property" },
        { "parts", "{}", "/phaseAccess/parts", "required" },
        { "parts/Lines/permission", "\"Edit\"", "/phaseAccess/parts/Lines/permission", "required" },
        { "parts/Lines/default", "-", "/phaseAccess/parts/Lines/default", "required" },
        { "parts/Lines/default", "\"write\"", "/phaseAccess/parts/Lines/default", "required" },
        { "parts/Lines/access/Draft", "\"write\"", "/phaseAccess/parts/Lines/access/Draft", "wrong-type" },
        { "parts/Lines/access/Nowhere", "\"read\"", "/phaseAccess/parts/Lines/access/Nowhere", "unknown-phase" },
        { "parts/Lines/colour", "1", "/phaseAccess/parts/Lines/colour", "unknown-property" },
        { "correct", "-", "/phaseAccess/correct", "required" },
        { "correct/permission", "\"x\"", "/phaseAccess/correct/permission", "required" },
        { "flags/canReopen/phases", "[\"Nowhere\"]", "/phaseAccess/flags/canReopen/phases", "unknown-phase" },
        { "flags/canReopen/phases", "[]", "/phaseAccess/flags/canReopen/phases", "required" },
        { "flags/canReopen/permission", "-", "/phaseAccess/flags/canReopen/permission", "required" },
        { "messages/reason", "-", "/phaseAccess/messages/reason", "required" },
        { "messages/other", "{}", "/phaseAccess/messages/other", "unknown-property" },
        { "messages/reason/code", "\"two words\"", "/phaseAccess/messages/reason/code", "invalid-name" },
        { "messages/reason/text", "{ \"en\": \"x\" }", "/phaseAccess/messages/reason/text", "missing-translation" },
        { "messages/reason/text", "{ \"en\": \"{who}\", \"fa\": \"x\" }", "/phaseAccess/messages/reason/text", "unknown-placeholder" },
        { "log/entity", "\"NoSuchTable\"", "/phaseAccess/log/entity", "unknown-entity" },
        { "log/entity", "\"ApplicationUser\"", "/phaseAccess/log/entity", "unknown-entity" },      // the identity tables are not a log
        { "log/map/Code", "-", "/phaseAccess/log/map", "required" },
        { "log/map/Code", "\"password\"", "/phaseAccess/log/map/Code", "wrong-source" },
        { "log/map/Colour", "\"part\"", "/phaseAccess/log/map/Colour", "unknown-property" },
        { "log/map/IsSecurityEvent", "\"part\"", "/phaseAccess/log/map/IsSecurityEvent", "unknown-property" },      // another type
        { "denial/reason", "-", "/phaseAccess/denial/reason", "required" },
        { "denial/action", "\"{who}\"", "/phaseAccess/denial/action", "unknown-placeholder" },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void A_mistake_in_the_phase_access_is_found_when_the_model_is_checked(string path, string value, string pointer, string code)
    {
        var payload = Payload(p =>
        {
            var steps = path.Split('/');
            JsonNode node = p;
            foreach (var step in steps[..^1]) node = node is JsonArray list ? list[int.Parse(step, CultureInfo.InvariantCulture)]! : node[step]!;
            var at = node.AsObject();
            if (value == "-") at.Remove(steps[^1]); else at[steps[^1]] = JsonNode.Parse(value);
        });
        Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);
    }

    // ---- the phase of a record

    [Theory]
    [InlineData("New", null, "Draft")]
    [InlineData("Open", null, "Working")]                 // no stage: the status
    [InlineData("New", "In work", "Working")]             // the exact stage is before the status
    [InlineData("Open", "READY for pickup", "Ready")]     // the text a stage starts with, in any case
    [InlineData("Open", "Checked", "Checked")]
    [InlineData("Open", "checked", "Working")]            // an exact stage is read with its case; then the status
    [InlineData("Done", "In work", "Done")]               // a final status is before the stage
    [InlineData("Open", "Somewhere", "Working")]
    [InlineData("Other", "Somewhere", "Draft")]           // nothing fits: the default phase
    [InlineData(null, null, "Draft")]
    [InlineData("Other", "", "Draft")]
    public void The_phase_is_a_final_status_then_the_stage_then_the_status_then_the_default(string? status, string? stage, string expected)
        => Assert.Equal(expected, Access().Resolve(status, stage).Key);

    // ---- the decision

    [Theory]
    [InlineData("Lines", "Draft", true, false, null, true, "Allowed", 200, "")]
    [InlineData("Lines", "Draft", false, true, "r", false, "NoRight", 403, "Desk.Edit is needed.")]
    [InlineData("Lines", "Working", true, true, "r", false, "PartReadOnly", 400, "Lines is read only at In work.")]
    [InlineData("Lines", "Done", true, true, "r", false, "TicketDone", 400, "The ticket is Done; Lines is read only.")]
    [InlineData("Lines", "Checked", false, true, "r", false, "NoRight", 403, "Desk.Edit is needed.")]
    [InlineData("Lines", "Checked", true, false, "r", false, "NoCorrection", 403, "Desk.Correct is needed to correct.")]
    [InlineData("Lines", "Checked", true, true, " ", false, "NoReason", 400, "Give a reason.")]
    [InlineData("Lines", "Checked", true, true, "typo", true, "Allowed", 200, "")]
    [InlineData("Hours", "Draft", true, true, "r", false, "PartHidden", 400, "Hours is not there (Draft).")]
    [InlineData("Hours", "Working", true, false, null, true, "Allowed", 200, "")]
    public void One_change_is_allowed_or_gets_the_first_refusal_that_applies(string part, string phase, bool permission, bool correction, string? reason, bool allowed, string code, int http, string message)
    {
        var access = Access();
        var (named, at) = (access.Parts[part], access.Phases.Single(p => p.Key == phase));
        var decision = access.Decide(named, at, permission, correction, reason);
        Assert.Equal((allowed, code, http, message, phase), (decision.Allowed, decision.Code, decision.HttpStatus, decision.Message.En, decision.Phase));
        // the page shows the controls exactly where a change with a reason is allowed
        Assert.Equal(access.Decide(named, at, permission, correction, "a reason").Allowed, access.ShowsControls(named, at, permission, correction));
    }

    [Fact]
    public void A_refusal_is_worded_in_both_languages_with_the_titles_of_the_part_and_the_phase()
    {
        var access = Access();
        var refusal = access.Decide(access.Parts["Hours"], access.Phases[0], true, true, null);
        Assert.Equal("«ساعت‌ها» در «پیش‌نویس» نیست.", refusal.Message.Fa);
        Assert.Equal(refusal.Message.Fa, refusal.Text.Resolve(new CultureInfo("fa")));
        Assert.Equal("Hours is not there (Draft).", refusal.Text.Resolve(new CultureInfo("en")));
    }

    [Fact]
    public void A_filled_value_is_not_read_as_a_template_again()
        => Assert.Equal("{b} and x, ", RecordPhaseAccess.Fill("{a} and {b}, {c}", t => t switch { "a" => "{b}", "b" => "x", _ => null }));

    // ---- a record of the database

    [Fact]
    public async Task The_phase_of_a_record_is_read_from_its_status_and_the_newest_instance_of_its_workflow()
    {
        using var db = Db((1, "New"), (2, "Open"), (3, "Done"));
        Stage(db, 1, "Checked", new DateTime(2026, 1, 1));
        Stage(db, 1, "In work", new DateTime(2026, 2, 1));      // the newest instance
        Stage(db, 3, "In work", new DateTime(2026, 1, 1));
        var service = Service(db, new Rights());
        async Task<string> Phase(int id) { var page = await service.PageAsync(Model, id, ["Clerk"]); return $"{page!.Phase.Key}|{page.Status}|{page.Stage}"; }
        Assert.Equal("Working|New|In work", await Phase(1));
        Assert.Equal("Working|Open|", await Phase(2));
        Assert.Equal("Done|Done|In work", await Phase(3));
        Assert.Null(await service.PageAsync(Model, 99, ["Clerk"]));
        Assert.Null(await service.PageAsync("desk.other", 1, ["Clerk"]));
    }

    [Fact]
    public async Task A_status_the_model_maps_to_its_own_values_names_the_phase_by_the_value_and_the_log_keeps_the_stored_text()
    {
        var payload = Payload(p => p["phases"]![4]!["status"] = "closed");
        payload["adopt"]!["columns"]!["status"] = JsonNode.Parse("""{ "column": "Status", "values": { "closed": "Completed" } }""");
        using var db = Db((1, "Completed"));
        var refused = await Service(db, new Rights("Desk.Edit"), payload).AuthorizeAsync(Model, 1, "Lines", "Edit", Clerk);
        Assert.Equal(("TicketDone", "Done"), (refused.Code, refused.Phase));
        Assert.Equal("Completed", (await db.WorkOrderChangeLogs.AsNoTracking().SingleAsync()).WorkOrderStatus);
    }

    [Fact]
    public async Task An_allowed_change_writes_nothing_until_it_is_recorded()
    {
        using var db = Db((1, "New"));
        var service = Service(db, new Rights("Desk.Edit"));
        Assert.True((await service.AuthorizeAsync(Model, 1, "Lines", "Add", Clerk)).Allowed);
        Assert.Empty(db.WorkOrderChangeLogs);

        await service.RecordChangeAsync(Model, 1, "Lines", "Add", Clerk, "55", "why", "a=1", "a=2");
        var row = await db.WorkOrderChangeLogs.AsNoTracking().SingleAsync();
        Assert.Equal("1|Lines|Add|55|Allowed|Allowed|New||70|7|ana|why|a=1|a=2|False|10.1.1.1", Line(row));
        Assert.InRange(row.ChangedDate, DateTime.Now.AddMinutes(-5), DateTime.Now);
    }

    private static string Line(WorkOrderChangeLog l) => string.Join("|", l.WorkOrderId, l.Section, l.Action, l.RecordRef, l.Outcome, l.Code, l.WorkOrderStatus, l.WorkflowStage, l.ChangedByEmployeeId, l.ChangedByUserId,
        l.ChangedByUserName, l.Reason, l.BeforeValue, l.AfterValue, l.IsSecurityEvent, l.IpAddress);

    [Fact]
    public async Task A_refusal_leaves_a_log_row_and_is_a_security_event_for_a_permission_or_in_a_final_phase()
    {
        using var db = Db((1, "Open"), (2, "New"), (3, "Done"));
        var rights = new Rights("Desk.Edit");
        var service = Service(db, rights);
        Assert.Equal("PartReadOnly", (await service.AuthorizeAsync(Model, 1, "Lines", "Edit", Clerk, null, "9")).Code);
        Assert.Equal("NoRight", (await service.AuthorizeAsync(Model, 2, "Lines", "Edit", Clerk with { Roles = ["Guest"] })).Code);
        Assert.Empty(rights.Denials);      // only a final phase
        Assert.Equal("TicketDone", (await service.AuthorizeAsync(Model, 3, "Lines", "Remove", Clerk, "please")).Code);

        Assert.Equal(["1|Lines|Edit|9|Denied|PartReadOnly|Open||70|7|ana||||False|10.1.1.1", "2|Lines|Edit||Denied|NoRight|New||70|7|ana||||True|10.1.1.1", "3|Lines|Remove||Denied|TicketDone|Done||70|7|ana|please|||True|10.1.1.1"],
            (await db.WorkOrderChangeLogs.AsNoTracking().OrderBy(l => l.WorkOrderChangeLogId).ToListAsync()).Select(Line));
        Assert.Equal(["7|Ticket|Change:Lines.Remove|3|10.1.1.1|DeniedByWorkflowState|A Done ticket (TicketDone)."], rights.Denials);
    }

    [Fact]
    public async Task A_missing_record_an_unnamed_one_and_a_model_or_part_that_is_not_set_up_are_refused_without_a_row()
    {
        using var db = Db((1, "New"));
        var service = Service(db, new Rights("Desk.Edit"));
        var answers = new List<string>();
        foreach (var (model, id, part) in new (string, int?, string)[] { (Model, 99, "Lines"), (Model, null, "Lines"), (Model, 1, "Nothing"), ("desk.other", 1, "Lines") })
        {
            var d = await service.AuthorizeAsync(model, id, part, "Edit", Clerk);
            answers.Add($"{d.Allowed}|{d.Code}|{d.HttpStatus}|{d.Phase}|{d.Message.En}");
        }
        Assert.Equal(["False|NoTicket|404||No such ticket.", "False|NotNamed|404||No ticket is named.", "False|NotSetUp|400||" + RecordPhaseAccess.NotSetUp.En, "False|NotSetUp|400||" + RecordPhaseAccess.NotSetUp.En], answers);
        Assert.Empty(db.WorkOrderChangeLogs);
    }

    [Fact]
    public async Task A_model_without_a_log_or_a_denial_still_refuses()
    {
        using var db = Db((3, "Done"));
        var rights = new Rights("Desk.Edit");
        var service = Service(db, rights, Payload(p => { p.Remove("log"); p.Remove("denial"); }));
        Assert.False((await service.AuthorizeAsync(Model, 3, "Lines", "Edit", Clerk)).Allowed);
        await service.RecordChangeAsync(Model, 3, "Lines", "Edit", Clerk, null, null, null, null);
        Assert.Empty(db.WorkOrderChangeLogs);
        Assert.Empty(rights.Denials);
    }

    [Fact]
    public async Task The_page_of_a_record_tells_the_access_the_controls_and_the_flags_of_the_user()
    {
        using var db = Db((1, "New"), (2, "Open"), (3, "Done"));
        Stage(db, 2, "Checked", new DateTime(2026, 1, 1));
        async Task<string> Show(int id, params string[] held)
        {
            var page = (await Service(db, new Rights(held)).PageAsync(Model, id, ["Clerk"]))!;
            return $"{page.LevelOf("Lines")} {page.Shows("Lines")} {page.LevelOf("Hours")} {page.Shows("Hours")} {page.Flag("canReopen")} {page.CanCorrect}";
        }
        Assert.Equal("Edit True Hidden False False False", await Show(1, "Desk.Edit", "Desk.Log", "Desk.Reopen"));
        Assert.Equal("Edit False Hidden False False False", await Show(1));
        Assert.Equal("Correct False Hidden False False False", await Show(2, "Desk.Edit"));
        Assert.Equal("Correct True Hidden False False True", await Show(2, "Desk.Edit", "Desk.Correct"));
        Assert.Equal("Read False Read False True False", await Show(3, "Desk.Edit", "Desk.Log", "Desk.Reopen"));
        Assert.Equal("Read False Read False False False", await Show(3, "Desk.Edit"));
        var any = (await Service(db, new Rights()).PageAsync(Model, 1, ["Clerk"]))!;
        Assert.Equal((false, PhaseLevel.Hidden, false), (any.Shows("Nothing"), any.LevelOf("Nothing"), any.Flag("nothing")));
    }

    // ---- the steps phase.check and phase.record

    private static IServiceScopeFactory Scopes(PEMSDbContext db, Rights rights)
        => new ServiceCollection().AddSingleton(db).AddSingleton<IRecordPhaseAccess>(Service(db, rights)).AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess()).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static ActionInvocation Step(string parameters, params (string Name, string? Value)[] values)
        => new(values.ToDictionary(v => v.Name, v => v.Value), "en", ["Clerk"], "ana", JsonNode.Parse(parameters)!.AsObject(), "10.1.1.1");

    [Fact]
    public async Task The_steps_ask_before_the_write_and_log_after_it()
    {
        using var db = Db((1, "New"), (2, "Open"));
        var scopes = Scopes(db, new Rights("Desk.Edit"));
        var check = new PhaseCheckStep(scopes); var record = new PhaseRecordStep(scopes);
        Assert.Equal(("phase.check", "phase.record"), (check.Key, record.Key));
        const string plain = """{ "recordType": "desk.ticket", "part": "Lines", "action": "Add" }""";

        var passed = await check.ExecuteAsync(Step(plain, ("recordId", "1")), CancellationToken.None);
        Assert.True(passed.Ok);
        Assert.Equal(["phase", "stage"], check.ReturnedKeys(null)!);
        Assert.Equal(("Draft", (string?)null), (passed.Returned!["phase"], passed.Returned["stage"]));          // no workflow runs for it
        var refused = await check.ExecuteAsync(Step(plain, ("recordId", "2"), ("recordRef", "8")), CancellationToken.None);
        Assert.False(refused.Ok);
        Assert.Equal("Lines is read only at In work.", refused.FormError!.Resolve(new CultureInfo("en")));
        Assert.Equal("ردیف‌ها فقط‌خواندنی است.", refused.FormError!.Resolve(new CultureInfo("fa")));

        Assert.True((await record.ExecuteAsync(Step("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "audit": "Code={code}", "before": "Was={old}" }""",
            ("recordId", "1"), ("recordRef", "5"), ("code", "A"), ("old", "B"), ("reason", "why")), CancellationToken.None)).Ok);
        Assert.Equal(["2|Lines|Add|8|Denied|PartReadOnly|Open||||ana||||False|10.1.1.1", "1|Lines|Add|5|Allowed|Allowed|New||||ana|why|Was=B|Code=A|False|10.1.1.1"],
            (await db.WorkOrderChangeLogs.AsNoTracking().OrderBy(l => l.WorkOrderChangeLogId).ToListAsync()).Select(Line));
    }

    [Fact]   // SCRUM-1385
    public async Task A_change_with_a_word_of_its_own_stands_in_the_log_by_it_with_the_status_it_left()
    {
        using var db = Db((1, "New"), (2, "Open"));
        var scopes = Scopes(db, new Rights("Desk.Edit"));
        const string named = """{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "logAs": "Reopen" }""";
        Assert.False((await new PhaseCheckStep(scopes).ExecuteAsync(Step(named, ("recordId", "2")), CancellationToken.None)).Ok);
        Assert.True((await new PhaseRecordStep(scopes).ExecuteAsync(Step(named, ("recordId", "1"), ("status", "Shut")), CancellationToken.None)).Ok);
        Assert.Equal([("Reopen", "Denied", "Open"), ("Reopen", "Allowed", "Shut")],
            (await db.WorkOrderChangeLogs.AsNoTracking().OrderBy(l => l.WorkOrderChangeLogId).ToListAsync()).Select(l => (l.Action, l.Outcome, l.WorkOrderStatus!)));
        Assert.Empty(new PhaseCheckStep(scopes).ValidateParameters(JsonNode.Parse(named)!.AsObject()));
        Assert.Equal("/logAs", new PhaseRecordStep(scopes).ValidateParameters(JsonNode.Parse(named.Replace("Reopen", "re open"))!.AsObject()).Single().Pointer);
    }

    [Fact]
    public async Task An_optional_step_passes_a_row_that_belongs_to_no_record_and_any_other_step_refuses_it()
    {
        using var db = Db((1, "New"));
        var scopes = Scopes(db, new Rights("Desk.Edit"));
        const string optional = """{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "optional": true }""";
        const string plain = """{ "recordType": "desk.ticket", "part": "Lines", "action": "Add" }""";
        Assert.True((await new PhaseCheckStep(scopes).ExecuteAsync(Step(optional, ("recordId", "")), CancellationToken.None)).Ok);
        Assert.True((await new PhaseRecordStep(scopes).ExecuteAsync(Step(optional), CancellationToken.None)).Ok);
        var refused = await new PhaseCheckStep(scopes).ExecuteAsync(Step(plain, ("recordId", "")), CancellationToken.None);
        Assert.Equal("No ticket is named.", refused.FormError!.Resolve(new CultureInfo("en")));
        Assert.Empty(db.WorkOrderChangeLogs);
    }

    [Theory]
    [InlineData("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "optional": true }""", "")]
    [InlineData("""{ "part": "Lines", "action": "Add" }""", "/recordType")]
    [InlineData("""{ "recordType": "desk.ticket", "part": "No pe", "action": "Add" }""", "/part")]
    [InlineData("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Fly" }""", "/action")]
    [InlineData("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "optional": "yes" }""", "/optional")]
    [InlineData("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Add", "audit": "x" }""", "/audit")]      // only phase.record writes a text
    public void The_parameters_of_a_step_are_checked_at_load(string parameters, string pointer)
        => Assert.Equal(pointer, string.Join(",", new PhaseCheckStep(null!).ValidateParameters(JsonNode.Parse(parameters)!.AsObject()).Select(e => e.Pointer)));

    [Fact]
    public void A_record_step_takes_the_texts_of_the_values()
    {
        var step = new PhaseRecordStep(null!);
        Assert.Empty(step.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Edit", "audit": "Code={code}", "before": "x" }""")!.AsObject()));
        Assert.Equal(["/audit"], step.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Edit", "audit": 5 }""")!.AsObject()).Select(e => e.Pointer));
        Assert.Equal(["required"], step.ValidateParameters(null).Select(e => e.Code));
    }

    // ---- the setting phaseGuard

    private sealed class FailingLog : IRecordPhaseAccess
    {
        public List<string> Asked { get; } = [];
        public Task<PhaseDecision> AuthorizeAsync(string recordType, int? recordId, string part, string action, PhaseCaller caller, string? reason = null, string? recordRef = null)
        { Asked.Add($"{recordType}|{recordId}|{part}|{action}|{reason}|{recordRef}"); return Task.FromResult(new PhaseDecision(true, "Allowed", new PhaseText("", ""), "Draft", 200)); }
        public Task RecordChangeAsync(string recordType, int recordId, string part, string action, PhaseCaller caller, string? recordRef, string? reason, string? before, string? after, string? status = null)
        { Asked.Add($"record {recordId}|{recordRef}|{before}|{after}"); throw new InvalidOperationException("the log is down"); }
        public Task<PhasePage?> PageAsync(string recordType, int recordId, IReadOnlyCollection<string> roles) => Task.FromResult<PhasePage?>(null);
    }

    [Fact]
    public async Task The_guard_takes_the_row_and_the_values_before_from_the_answer_and_a_log_that_fails_never_undoes_the_change()
    {
        var phases = new FailingLog();
        var services = new ServiceCollection().AddSingleton<IRecordPhaseAccess>(phases).BuildServiceProvider();
        var guard = JsonNode.Parse("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Remove", "recordId": "id", "reason": "why", "audit": "On={on}; At={at:yyyy}", "recordRefFromResult": true, "beforeFromResult": true }""")!.AsObject();
        var (refusal, plan) = await PhaseGuard.AuthorizeAsync(services, guard, s => s switch { "id" => "4", "why" => "typo", _ => null }, Clerk);
        Assert.Null(refusal);
        var arguments = new Dictionary<string, object?> { ["on"] = true, ["at"] = new DateTime(2026, 5, 1) };
        await PhaseGuard.RecordAsync(services, plan!, Clerk, arguments, (true, "", "Old=1", 12));
        await PhaseGuard.RecordAsync(services, plan!, Clerk, arguments, 13);
        Assert.Equal(["desk.ticket|4|Lines|Remove|typo|", "record 4|12|Old=1|On=True; At=2026", "record 4|13||On=True; At=2026"], phases.Asked);
    }

    [Fact]
    public async Task Without_the_service_a_guarded_action_is_refused()
    {
        var guard = JsonNode.Parse("""{ "recordType": "desk.ticket", "part": "Lines", "action": "Edit", "recordId": "field:id" }""")!.AsObject();
        var (refusal, plan) = await PhaseGuard.AuthorizeAsync(new ServiceCollection().BuildServiceProvider(), guard, _ => "1", Clerk);
        Assert.Null(plan);
        Assert.Equal(RecordPhaseAccess.NotSetUp.En, refusal!.FormError!.Resolve(new CultureInfo("en")));
    }

    // ---- the columns of a grid

    private const string Grid = """
        { "entity": "Project", "fields": ["ProjectName", "Status"], "sort": ["ProjectName"],
          "phase": { "recordType": "desk.ticket", "record": "ProjectId", "columns": { "canEdit": "controls:Lines", "level": "access:Hours", "reopen": "flag:canReopen", "at": "phase", "atTitle": "phaseTitle", "over": "final", "corrects": "canCorrect" } },
          "computed": [ { "name": "canClose", "expression": "canEdit && Status == 'New'" } ] }
        """;

    [Fact]
    public async Task A_grid_shows_the_phase_access_of_the_record_of_each_row_and_a_computed_column_reads_it()
    {
        using var db = Db((1, "New"), (2, "Open"), (3, "Done"));
        var parameters = JsonNode.Parse(Grid)!.AsObject();
        var grid = new EntityGridProvider(Scopes(db, new Rights("Desk.Edit", "Desk.Reopen")), Catalog);
        Assert.Empty(grid.ValidateParameters(parameters));
        async Task<List<string>> Rows(string culture)
        {
            var request = new GridDataRequest(GridRequest.FromQuery([]), culture, ["Clerk"], "ana", parameters.ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));
            return (await grid.QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>()
                .Select(r => string.Join(" ", r["canEdit"], r["level"], r["reopen"], r["at"], r["atTitle"], r["over"], r["corrects"], r["canClose"])).ToList();
        }
        Assert.Equal(["True hidden False Draft Draft False False True", "False edit False Working In work False False False", "False read True Done Done True False False"], await Rows("en"));
        Assert.Equal("True hidden False Draft پیش‌نویس False False True", (await Rows("fa"))[0]);
    }

    [Theory]
    [InlineData("recordType", "\"ticket\"", "/phase/recordType", "required")]
    [InlineData("record", "\"ClientName\"", "/phase/record", "not-exposed")]
    [InlineData("columns", "{}", "/phase/columns", "required")]
    [InlineData("columns", "{ \"status\": \"phase\" }", "/phase/columns/status", "duplicate")]
    [InlineData("columns", "{ \"can edit\": \"phase\" }", "/phase/columns/can edit", "invalid-name")]
    [InlineData("columns", "{ \"canEdit\": \"Lines\" }", "/phase/columns/canEdit", "wrong-type")]
    [InlineData("colour", "1", "/phase/colour", "unknown-property")]
    public void The_phase_setting_of_a_grid_is_checked_at_load(string name, string value, string pointer, string code)
    {
        var parameters = JsonNode.Parse(Grid)!.AsObject();
        parameters.Remove("computed");
        parameters["phase"]![name] = JsonNode.Parse(value);
        Assert.Contains(new EntityGridProvider(null!, Catalog).ValidateParameters(parameters), e => e.Pointer == pointer && e.Code == code);
    }
}
