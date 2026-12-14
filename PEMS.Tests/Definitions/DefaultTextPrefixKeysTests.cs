using System.Text.RegularExpressions;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Migration;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Correspondence;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1279: the engine texts whose key is built from a prefix and a value (<c>changeSet.status.*</c>, <c>changeSet.section.*</c>, <c>changeSet.severity.*</c>,
/// <c>letters.dashboard.*</c>, <c>migrator.action.*</c>) are in default-texts.json, in fa and en, for every value of the constants or enums the code builds them from.
/// The keys written whole in the code are checked by <c>PEMS.UI.Tests.DefaultTextsTests.Every_key_the_code_asks_for_is_in_the_resource</c>; a prefix key is out of its reach.
/// </summary>
public sealed class DefaultTextPrefixKeysTests
{
    private static readonly Regex Persian = new(@"[؀-ۿ]", RegexOptions.Compiled);

    private static void AllIn(string prefix, IEnumerable<string> values)
    {
        var list = values.Distinct(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(list);
        var missing = list.Where(v => DefaultTexts.Find(prefix + v) is null).Select(v => prefix + v).ToList();
        Assert.True(missing.Count == 0, "missing in default-texts.json: " + string.Join(", ", missing));
        foreach (var v in list)
        {
            var text = DefaultTexts.Find(prefix + v)!;
            Assert.False(string.IsNullOrWhiteSpace(DefaultTexts.In(text, "en")), prefix + v);
            Assert.Matches(Persian, DefaultTexts.In(text, "fa"));
        }
    }

    [Fact]
    public void Every_status_of_a_change_set_and_of_its_items_has_a_text()
        => AllIn("changeSet.status.", ChangeSetStatus.All.Concat(ChangeSetItemStatus.All));

    [Fact]
    public void Every_section_and_severity_of_the_check_has_a_text()
    {
        AllIn("changeSet.section.", ChangeSetSections.All);
        AllIn("changeSet.severity.", ChangeSetSeverities.All);
    }

    [Fact]
    public void Every_package_action_has_a_text_and_a_refused_package_has_its_own_sentence()
    {
        // MigratorCenter: a refused package is told by migrator.refused; every other action names itself through migrator.action.{action}
        AllIn("migrator.action.", Enum.GetValues<PackageAction>().Where(a => a != PackageAction.Refused).Select(a => a.ToString().ToLowerInvariant()));
        Assert.NotNull(DefaultTexts.Find("migrator.refused"));
    }

    [Fact]
    public void Every_letter_status_type_priority_age_and_attention_reason_of_the_dashboard_has_a_text()
    {
        var statuses = LetterAccessRules.PreSendStatuses.Concat(LetterResponseRules.AnsweredChildStatuses).Concat(LetterResponseRules.FinishedStatuses)
            .Concat([LetterReviewDecisions.Approved, LetterReviewDecisions.ReturnedForRevision, LetterReviewDecisions.Rejected]);
        AllIn("letters.dashboard.", statuses);
        AllIn("letters.dashboard.", LetterTemplateService.LetterTypes.Concat(LetterComposeRules.ComposableTypes));
        AllIn("letters.dashboard.", LetterTemplateService.Priorities.Concat(LetterComposeRules.Priorities));
        AllIn("letters.dashboard.", LetterAgingBuckets.All);
        AllIn("letters.dashboard.", LetterAttentionReasons.All);
    }
}
