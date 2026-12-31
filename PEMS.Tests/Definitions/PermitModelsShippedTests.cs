using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1120, 1122, 1123, 1124: the permits: what the execution gate and the authority check answer, the right, the confirmation and the authority check of
/// every action, and the rules the module brings. No database.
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
    public void Every_model_of_a_permit_stands_on_the_table_that_holds_its_stored_rows(string slug)
        => Assert.NotNull(ModelRecords.Parse("permits", slug, ShippedDefinitions.Payload("model", "permits." + slug).ToJsonString()).Adopt);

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
            steps["ready"]["parameters"]!["measures"]!.AsArray().Select(m => (string)m!["model"]!).Distinct().OrderBy(k => k, StringComparer.Ordinal));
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
        Assert.Equal(new[] { "وضعیت مجوز", "منقضی نشدن مجوز", "نبود تعارض شدید حل‌نشده" }, answers.Keys.ToArray());
        Assert.All(answers.Values, a => Assert.True(a.Passed));
        Assert.Equal("وضعیت: Issued", answers["وضعیت مجوز"].Detail);
    }

    [Fact]
    public void A_permit_without_an_end_never_expires_and_one_that_ended_says_when()
    {
        Assert.True(Gate(Row(), until: null)["منقضی نشدن مجوز"].Passed);
        var ended = Gate(Row(), until: "2026-12-24T09:30:00")["منقضی نشدن مجوز"];
        Assert.False(ended.Passed);
        Assert.Equal("مجوز کار در 2026-12-24 09:30 منقضی شده.", ended.Detail);
    }

    [Theory]
    [InlineData(0, 0, false, "ایزوله‌سازی برای این نوع مجوز کار الزامی است ولی نقطه‌ای ثبت نشده.")]
    [InlineData(3, 1, false, "همه‌ی نقاط ایزوله‌سازی هنوز تأییدشده نیستند.")]
    [InlineData(3, 0, true, "همه‌ی 3 نقطه‌ی ایزوله‌سازی تأییدشده است.")]
    public void A_required_isolation_needs_points_and_all_of_them_verified(int points, int unverified, bool passed, string text)
    {
        var answer = Gate(Row(("requirement", Row(("require-isolation", true), ("require-gas-test", false))), ("points", points), ("unverified", unverified)))["تأیید ایزوله‌سازی"];
        Assert.Equal((passed, text), (answer.Passed, answer.Detail));
    }

    [Theory]
    [InlineData(null, null, null, false, "تست گاز برای این نوع مجوز کار الزامی است ولی ثبت نشده.")]
    [InlineData("failed", "Failed", "2026-12-24T11:00:00", false, "آخرین تست گاز «Failed» است.")]
    [InlineData("passed", "Passed", "2026-12-24T09:59:00", false, "آخرین تست گاز منقضی شده است.")]
    [InlineData("passed", "Passed", "2026-12-24T10:30:00", true, "آخرین تست گاز معتبر است.")]
    public void A_required_gas_test_must_be_the_latest_passed_and_not_expired(string? state, string? stored, string? until, bool passed, string text)
    {
        var test = state is null ? null : Row(("state", state), ("state.stored", stored), ("valid-until", until));
        var answer = Gate(Row(("requirement", Row(("require-isolation", false), ("require-gas-test", true))), ("test", test)))["تست گاز معتبر"];
        Assert.Equal((passed, text), (answer.Passed, answer.Detail));
    }

    [Fact]
    public void A_high_conflict_blocks_and_a_lower_one_only_advises()
    {
        var answers = Gate(Row(("high", 2), ("other", 1)));
        var high = answers["نبود تعارض شدید حل‌نشده"];
        Assert.Equal((false, false, "2 تعارض SIMOPS با شدت زیاد حل‌نشده."), (high.Passed, high.Advisory, high.Detail));
        Assert.True(answers["سایر تعارض‌های حل‌نشده"].Advisory);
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
        => Assert.Equal("هویت کاربر و حساب فعال: حساب کاربری غیرفعال است. | نقش کاربر و اختیار مجوز: نقش کاربر اجازه‌ی «Approve» روی ماژول «Permit» را ندارد.", Authority(holds: false, active: false));

    [Fact]
    public void A_competency_rule_asks_the_certification_first_then_the_qualification()
    {
        const string name = "صلاحیت لازم و اعتبار گواهینامه: ";
        var both = Row(("certification", 3), ("certificationName", "Gas tester"), ("qualification", 4), ("qualificationName", "HSE"));
        Assert.Equal(name + "گواهینامه‌ی الزامی «Gas tester» یافت نشد یا منقضی شده.", Authority(both, qualifications: 1));
        Assert.Equal("", Authority(both, certifications: 1));
        var second = Row(("certification", null), ("qualification", 4), ("qualificationName", "HSE"));
        Assert.Equal(name + "صلاحیت الزامی «HSE» یافت نشد یا منقضی شده.", Authority(second));
        Assert.Equal(name + "کارمند مرتبط با این کاربر پیدا نشد - ارزیابی صلاحیت ممکن نیست.", Authority(second, employee: null, qualifications: 1));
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
    public void An_emergency_override_is_shown_as_one_with_the_conditions_it_bypassed()
    {
        var shown = ShippedDefinitions.Payload("data-source", "permit-gate-decisions")["parameters"]!["computed"]!.AsArray().ToDictionary(c => (string)c!["name"]!, c => (string)c!["expression"]!);
        string? Of(string name, bool over) => (string?)ExpressionCompiler.Compile(shown[name], ["row"]).Evaluate(new ExpressionContext(new Dictionary<string, object?>
            { ["row"] = ShippedRows.Row(("is-override", over), ("result", "Eligible"), ("reasons", "No gas test"), ("override-reason", "Fire")) }, new DateTime(2026, 12, 23)));

        Assert.Equal(("Override", "No gas test", "Fire"), (Of("resultText", true), Of("bypassed", true), Of("reasonText", true)));
        Assert.Equal(("Eligible", "", "No gas test"), (Of("resultText", false), Of("bypassed", false), Of("reasonText", false)));
    }

    [Fact]
    public void A_blocked_start_of_work_leaves_its_decision_behind_and_a_passed_one_moves_the_permit()
    {
        var steps = ShippedDefinitions.Payload("action", "execution-gate-start-work")["parameters"]!["steps"]!.AsArray().ToDictionary(s => s!["as"]!.GetValue<string>(), s => s!);
        Assert.True(steps["blocked"]["afterRefusal"]!.GetValue<bool>());
        Assert.Equal("permits.gate-decision", steps["blocked"]["parameters"]!["model"]!.GetValue<string>());
        Assert.Equal("literal:start-work", steps["move"]["values"]!["transition"]!.GetValue<string>());
        Assert.True(steps.Keys.ToList().IndexOf("eligible") < steps.Keys.ToList().IndexOf("move"));
    }

    // ---- the rules the module brings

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

    // ---- who keeps the limits and rules

    [Theory]
    [InlineData("gas-limit", "permit-gas-limits")]
    [InlineData("gas-validity", "permit-gas-validities")]
    [InlineData("execution-requirement", "permit-execution-requirements")]
    [InlineData("simops-rule", "permit-simops-rules")]
    [InlineData("competency-requirement", "permit-competency-requirements")]
    public void Every_limit_has_a_list_and_a_form_under_one_right(string slug, string page)
    {
        const string right = "Permit.Configure";
        Assert.Equal(right, (string?)ShippedDefinitions.Payload("data-source", page)["permission"]);
        foreach (var verb in new[] { "create", "edit", "toggle" })
        {
            var action = ShippedDefinitions.Payload("action", $"{page}-{verb}");
            Assert.Equal(right, (string?)action["permission"] ?? (string?)action["parameters"]!["permission"]);
        }
        Assert.Equal("/f/" + page, (string?)Limits().Select(p => p["inputs"]?["blocks"]?[0]?["href"]).Single(h => (string?)h == "/f/" + page));
        Assert.Contains(Limits(), p => (string?)p["component"] == "def:" + page);
        Assert.NotEmpty(ShippedDefinitions.Payload("model", "permits." + slug)["rules"]!["unique"]!.AsArray());   // two rows for one thing would contradict each other
    }

    private static IEnumerable<JsonObject> Limits()
        => ((JsonObject)ShippedDefinitions.Payload("page", "permit-limits")["regions"]!).SelectMany(r => r.Value!.AsArray()).OfType<JsonObject>();

    [Fact]
    public void The_limits_of_permits_are_kept_by_the_HSE_role()
    {
        Assert.Equal("Permit.Configure", (string?)ShippedDefinitions.Payload("page", "permit-limits")["permission"]);
        Assert.Contains("Permit.Configure", ShippedDefinitions.Rights("permit-governance")["HSE"]);
    }

    [Fact]
    public void A_competency_rule_names_the_actions_the_authority_check_asks_for()
    {
        var asked = ShippedDefinitions.Payload("data-source", "permit-authority")["parameters"]!["cases"]!.AsArray().Select(c => (string)c!["values"]!["action"]!);
        var action = ModelRecords.Parse("permits", "competency-requirement", ShippedDefinitions.Payload("model", "permits.competency-requirement").ToJsonString()).Field("action")!;
        Assert.Equal(asked.Order(StringComparer.Ordinal), action.Choices!.Select(c => c.Value).Order(StringComparer.Ordinal));
    }
}
