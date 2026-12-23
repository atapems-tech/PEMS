using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350: two inputs of a flow step (section transitions).
//   "deny": [ { "when": "...", "message": {...}, "override": ["Desk.Lead"] } ]
//       a user with one of the named roles may take the step although the rule holds; the override is written to the authorization log in the step's transaction (who, which step, which
//       record, the rule's message and the comment). Without "override" the rule refuses everyone.
//   "comment": "required"
//       the step is refused without a comment.
// Nothing here names a module.

/// <summary>SCRUM-1350: the deny rules of a flow step some roles may pass, with a row in the authorization log.</summary>
public static class FlowStepOverride
{
    public const string Property = "override";

    /// <summary>The decision the authorization log holds for a step taken against a rule (the word the old services wrote).</summary>
    public const string Decision = "SoDOverride";

    /// <summary>What a step's <c>comment</c> says when it needs one.</summary>
    public const string CommentRequired = "required";

    public static TranslatableText CommentNeeded { get; } = TranslatableText.Of(("en", "A comment is required for this step."), ("fa", "برای این گام توضیح الزامی است."));

    private static bool Passes(JsonObject rule, FlowUser user) => EntityJson.Names(rule[Property]).Any(r => user.Roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    /// <summary>The rules of <paramref name="deny"/> that bind the user.</summary>
    public static JsonArray Binding(JsonArray deny, FlowUser user) => Pick(deny, user, passed: false);

    /// <summary>The rules of <paramref name="deny"/> a role of the user passes.</summary>
    public static JsonArray Passed(JsonArray deny, FlowUser user) => Pick(deny, user, passed: true);

    private static JsonArray Pick(JsonArray deny, FlowUser user, bool passed)
        => new(deny.OfType<JsonObject>().Where(r => Passes(r, user) == passed).Select(r => r.DeepClone()).ToArray());

    /// <summary>The definition check of <c>override</c>: a list of role names.</summary>
    public static IEnumerable<DefinitionFieldError> Check(JsonNode? deny)
    {
        if (deny is not JsonArray rules) yield break;
        for (var i = 0; i < rules.Count; i++)
            if (rules[i] is JsonObject rule && rule[Property] is { } roles
                && (roles is not JsonArray list || list.Count == 0 || list.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r)))))
                yield return new($"/deny/{i}/{Property}", "wrong-type", "Def_Err_Type", "override lists the roles that may take the step against this rule (the override is logged).");
    }

    /// <summary>Writes the override to the authorization log, in the running transaction of the step.</summary>
    public static async Task LogAsync(PEMSDbContext db, RecordType type, int id, FlowTransition step, TranslatableText rule, string? comment, ActionInvocation invocation, CancellationToken ct)
    {
        var user = invocation.UserName is null ? null : await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        db.AuthorizationAuditLogs.Add(new AuthorizationAuditLog
        {
            UserId = user, ResourceName = type.Key, ActionName = step.Slug, ResourceId = id.ToString(CultureInfo.InvariantCulture), Decision = Decision,
            Reason = $"{invocation.UserName} overrode: {rule.Resolve(new CultureInfo("en"))} Comment: {comment}", IpAddress = invocation.IpAddress, Timestamp = DateTime.Now,
        });
        await db.SaveChangesAsync(ct);
    }
}
