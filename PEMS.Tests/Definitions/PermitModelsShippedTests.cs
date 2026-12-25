using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1120, 1122, 1123, 1124: spec tests over the shipped permit definitions in place of the deleted permit services: the models parse with their tables, the execution gate and the authority check answer
/// as the services did, every action keeps its permission and its confirmation, and the module seeds the rules the seeders wrote. No database.
/// </summary>
public sealed class PermitModelsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0);

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    [Theory]
    [InlineData("permit")]
    [InlineData("isolation-point")]
    [InlineData("gas-test")]
    [InlineData("gas-reading")]
    [InlineData("gas-limit")]
    [InlineData("gas-validity")]
    [InlineData("simops-conflict")]
    [InlineData("simops-rule")]
    [InlineData("execution-requirement")]
    [InlineData("competency-requirement")]
    [InlineData("gate-decision")]
    [InlineData("permit-history")]
    [InlineData("isolation-history")]
    [InlineData("gas-test-history")]
    [InlineData("simops-history")]
    public void The_models_parse_with_their_table(string slug)
    {
        var type = ModelRecords.Parse("permits", slug, ShippedDefinitions.Payload("model", "permits." + slug).ToJsonString());
        Assert.NotEmpty(type.Fields);
        Assert.NotNull(type.Adopt);
    }

    [Fact]
    public void The_permit_functions_are_gone_and_the_screens_hold_only_their_pages()
    {
        Assert.DoesNotContain(typeof(RecordChecksProvider).Assembly.GetTypes(), t => t.Namespace == "PEMS.Web.Functions.Permits");
        foreach (var screen in new[] { "core.permits", "core.permit-details" })
            Assert.Equal(new[] { "pages", "screen" }, ShippedDefinitions.ContainerPayload("screen", screen).Select(s => s.Key).Where(k => k != "menu").OrderBy(k => k, StringComparer.Ordinal).ToArray());   // its place in the menu is no function
    }

    // ---- who counts the permit rows outside the module

    [Fact]
    public void The_release_of_a_work_order_reads_the_permit_rows_whoever_releases_it()
    {
        var steps = ShippedDefinitions.Payload("action", "work-order-release")["parameters"]!["steps"]!.AsArray().OfType<JsonObject>()
            .Where(s => s.ToJsonString().Contains("\"permits.", StringComparison.Ordinal)).ToDictionary(s => (string)s["as"]!);
        Assert.Equal(["permit", "ready"], steps.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("WorkOrder.View", (string?)steps["permit"]["parameters"]!["permission"]);   // a reader of work orders without Permit.View
        Assert.Equal(RecordMeasureAction.HandlerKey, (string?)steps["ready"]["handler"]);        // counts for every reader
        Assert.Equal(["permits.execution-requirement", "permits.gas-test", "permits.isolation-point"],
            steps["ready"]["parameters"]!["measures"]!.AsArray().Select(m => (string)m!["recordType"]!).Distinct().OrderBy(k => k, StringComparer.Ordinal));
    }

    // ---- the execution gate

    private static Dictionary<string, RecordChecksProvider.Answer> Gate(Dictionary<string, object?> facts, string state = "issued", string stored = "Issued", string? until = "2026-12-24T18:00:00")
    {
        var checks = ShippedDefinitions.Payload("data-source", "permit-gate-checks")["parameters"]!["checks"]!.AsArray();
        var all = Row(("high", 0), ("other", 0), ("requirement", null), ("points", 0), ("unverified", 0), ("test", null));
        foreach (var (name, value) in facts) all[name] = value;
        var roots = Row(("record", Row(("is-active", true), ("state", state), ("state.stored", stored), ("valid-to", until))), ("facts", all), ("user", Row()), ("case", Row()));
        return RecordChecksProvider.Ask(checks, null, roots, CultureInfo.GetCultureInfo("fa"), Now).ToDictionary(a => a.Name);
    }

    [Fact]
    public void A_permit_type_without_a_requirement_asks_the_three_required_checks_and_passes()
    {
        var answers = Gate(Row());
        Assert.Equal(new[] { "Permit Status", "Permit Not Expired", "No Unresolved High SIMOPS" }, answers.Keys.ToArray());
        Assert.All(answers.Values, a => Assert.True(a.Passed));
        Assert.Equal("وضعیت: Issued", answers["Permit Status"].Detail);
    }

    [Fact]
    public void A_permit_without_an_end_never_expires_and_one_that_ended_says_when()
    {
        Assert.True(Gate(Row(), until: null)["Permit Not Expired"].Passed);
        var ended = Gate(Row(), until: "2026-12-24T09:30:00")["Permit Not Expired"];
        Assert.False(ended.Passed);
        Assert.Equal("Permit در 2026-12-24 09:30 منقضی شده.", ended.Detail);
    }

    [Theory]
    [InlineData(0, 0, false, "ایزوله‌سازی برای این نوع Permit الزامی است ولی نقطه‌ای ثبت نشده.")]
    [InlineData(3, 1, false, "همه‌ی نقاط ایزوله‌سازی هنوز Verified نیستند.")]
    [InlineData(3, 0, true, "همه‌ی 3 نقطه‌ی ایزوله‌سازی Verified است.")]
    public void A_required_isolation_needs_points_and_all_of_them_verified(int points, int unverified, bool passed, string text)
    {
        var answer = Gate(Row(("requirement", Row(("require-isolation", true), ("require-gas-test", false))), ("points", points), ("unverified", unverified)))["Isolation Verified"];
        Assert.Equal((passed, text), (answer.Passed, answer.Detail));
    }

    [Theory]
    [InlineData(null, null, null, false, "تست گاز برای این نوع Permit الزامی است ولی ثبت نشده.")]
    [InlineData("failed", "Failed", "2026-12-24T11:00:00", false, "آخرین تست گاز «Failed» است.")]
    [InlineData("passed", "Passed", "2026-12-24T09:59:00", false, "آخرین تست گاز منقضی شده است.")]
    [InlineData("passed", "Passed", "2026-12-24T10:30:00", true, "آخرین تست گاز معتبر است.")]
    public void A_required_gas_test_must_be_the_latest_passed_and_not_expired(string? state, string? stored, string? until, bool passed, string text)
    {
        var test = state is null ? null : Row(("state", state), ("state.stored", stored), ("valid-until", until));
        var answer = Gate(Row(("requirement", Row(("require-isolation", false), ("require-gas-test", true))), ("test", test)))["Valid Gas Test"];
        Assert.Equal((passed, text), (answer.Passed, answer.Detail));
    }

    [Fact]
    public void A_high_conflict_blocks_and_a_lower_one_only_advises()
    {
        var answers = Gate(Row(("high", 2), ("other", 1)));
        var high = answers["No Unresolved High SIMOPS"];
        Assert.Equal((false, false, "2 تعارض SIMOPS با شدت High حل‌نشده."), (high.Passed, high.Advisory, high.Detail));
        Assert.True(answers["Other Unresolved SIMOPS"].Advisory);
        Assert.Equal(1, RecordChecksProvider.Summary(1, answers.Values.ToList(), new JsonObject())["failed"]);
    }

    // ---- the authority over a permit

    private static string Authority(Dictionary<string, object?>? requirement = null, bool holds = true, bool active = true, int? employee = 5, int certifications = 0, int qualifications = 0)
    {
        var checks = ShippedDefinitions.Payload("data-source", "permit-authority")["parameters"]!["checks"]!.AsArray();
        var summary = ShippedDefinitions.Payload("data-source", "permit-authority-check")["parameters"]!["summary"]!.AsObject();
        var roots = Row(("record", Row(("is-active", true))), ("facts", Row(("requirement", requirement), ("certifications", certifications), ("qualifications", qualifications))),
            ("user", Row(("found", true), ("active", active), ("employee", employee))), ("case", Row(("holds", holds), ("module", "Permit"), ("action", "Approve"))));
        return (string)RecordChecksProvider.Summary(1, RecordChecksProvider.Ask(checks, null, roots, CultureInfo.GetCultureInfo("fa"), Now).ToList(), summary)["text"]!;
    }

    [Fact]
    public void An_active_user_with_the_right_and_no_competency_rule_is_not_refused() => Assert.Equal("", Authority());

    [Fact]
    public void Each_failed_check_is_named_in_the_refusal()
        => Assert.Equal("User Identity / Active Account: حساب کاربری غیرفعال است. | Assigned Role / Permit Role Authority: نقش کاربر اجازه‌ی «Approve» روی ماژول «Permit» را ندارد.", Authority(holds: false, active: false));

    [Fact]
    public void A_competency_rule_asks_the_certification_first_then_the_qualification()
    {
        const string name = "Required Competency / Certification Validity: ";
        var both = Row(("certification", 3), ("certificationName", "Gas tester"), ("qualification", 4), ("qualificationName", "HSE"));
        Assert.Equal(name + "گواهینامه‌ی الزامی «Gas tester» یافت نشد یا منقضی شده.", Authority(both, qualifications: 1));
        Assert.Equal("", Authority(both, certifications: 1));
        var second = Row(("certification", null), ("qualification", 4), ("qualificationName", "HSE"));
        Assert.Equal(name + "صلاحیت الزامی «HSE» یافت نشد یا منقضی شده.", Authority(second));
        Assert.Equal(name + "کارمند مرتبط با این کاربر پیدا نشد - ارزیابی Competency ممکن نیست.", Authority(second, employee: null, qualifications: 1));
        Assert.Equal("", Authority(Row(("certification", null), ("qualification", null))));
    }

    // ---- the actions

    [Theory]
    [InlineData("permit-create", "Permit.Create", null, null)]
    [InlineData("permit-advance", null, null, null)]
    [InlineData("permit-submit-for-approval", "Permit.Submit", null, null)]
    [InlineData("permit-respond-approval", null, "Permit.RespondApproval", "step:decision.case")]
    [InlineData("permit-return-for-rework", "Permit.Reject", null, null)]
    [InlineData("permit-suspend", "Permit.Suspend", null, null)]
    [InlineData("permit-close", "Permit.Close", "Permit.Close", "literal:close")]
    [InlineData("permit-cancel", "Permit.Cancel", null, null)]
    [InlineData("permit-revoke", "Permit.Revoke", null, null)]
    [InlineData("execution-gate-start-work", "ExecutionGate.StartWork", "ExecutionGate.StartWork", "literal:start")]
    [InlineData("execution-gate-emergency-override", "ExecutionGate.EmergencyOverride", "ExecutionGate.EmergencyOverride", "literal:override")]
    [InlineData("isolation-create", "LOTO.Create", null, null)]
    [InlineData("isolation-mark-isolated", "LOTO.Isolate", null, null)]
    [InlineData("isolation-verify", "LOTO.Verify", "LOTO.Verify", "literal:verify")]
    [InlineData("isolation-deisolate", "LOTO.Deisolate", null, null)]
    [InlineData("isolation-cancel", "LOTO.Cancel", null, null)]
    [InlineData("gas-test-create", "GasTest.Create", null, null)]
    [InlineData("gas-test-invalidate", "GasTest.Invalidate", null, null)]
    [InlineData("simops-create", "Simops.Create", null, null)]
    [InlineData("simops-confirm", "Simops.Confirm", "Simops.Confirm", "literal:confirm")]
    [InlineData("simops-resolve", "Simops.Resolve", "Simops.Resolve", "literal:resolve")]
    [InlineData("simops-accept-risk", "Simops.AcceptRisk", "Simops.AcceptRisk", "literal:accept")]
    public void Every_action_keeps_its_permission_its_confirmation_and_its_authority_check(string key, string? permission, string? stepUp, string? authority)
    {
        var action = ShippedDefinitions.Payload("action", key);
        Assert.Equal(permission, action["permission"]?.GetValue<string>());
        Assert.Equal(stepUp, action["stepUp"] is { } asked ? $"{asked["resource"]}.{asked["action"]}" : null);
        var steps = action["parameters"]!["steps"]!.AsArray();
        var check = steps.FirstOrDefault(s => s!["parameters"]?["source"]?.GetValue<string>() == "permit-authority-check");
        Assert.Equal(authority, check?["values"]?["case"]?.GetValue<string>());
        if (check is null) return;
        var refusal = steps[steps.IndexOf(check) + 1]!;   // the answer is asked for right after it is read, before anything is written
        Assert.Equal("values.compute", refusal["handler"]!.GetValue<string>());
        Assert.Equal("step:authority.failed", refusal["values"]!["failed"]!.GetValue<string>());
        Assert.All(steps.Take(steps.IndexOf(check)), s => Assert.Equal("values.compute", s!["handler"]!.GetValue<string>()));
    }

    [Fact]
    public void A_blocked_start_of_work_leaves_its_decision_behind_and_a_passed_one_moves_the_permit()
    {
        var steps = ShippedDefinitions.Payload("action", "execution-gate-start-work")["parameters"]!["steps"]!.AsArray().ToDictionary(s => s!["as"]!.GetValue<string>(), s => s!);
        Assert.True(steps["blocked"]["afterRefusal"]!.GetValue<bool>());
        Assert.Equal("permits.gate-decision", steps["blocked"]["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("literal:start-work", steps["move"]["values"]!["transition"]!.GetValue<string>());
        Assert.True(steps.Keys.ToList().IndexOf("eligible") < steps.Keys.ToList().IndexOf("move"));
    }

    // ---- the rules the seeders wrote

    [Theory]
    [InlineData("permits-execution-requirement", 9)]
    [InlineData("permits-gas-limit", 4)]
    [InlineData("permits-gas-validity", 1)]
    [InlineData("permits-simops-rule", 5)]
    public void The_module_seeds_the_rules_and_only_adds_the_missing_ones(string list, int rows)
    {
        var seed = ShippedDefinitions.Payload("reference-data", list);
        Assert.Equal(rows, seed["rows"]!.AsArray().Count);
        Assert.NotEmpty(seed["addMissing"]!.AsArray());
    }
}
