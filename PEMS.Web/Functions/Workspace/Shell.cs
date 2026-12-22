using PEMS.Web.Security;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Workspace;

/// <summary>SCRUM-841: an answer that leads the browser on: RedirectUrl is a path of this site. The file host (<c>GET /x/{key}</c>) redirects to it; a refusal (Success false) is a 404.</summary>
public sealed record ShellRedirect(bool Success, string? Error, string RedirectUrl);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module workspace: the operations of the area Shell, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-841: what NotificationController.Open and DocumentRegisterController.Open did (see the contract below): the same rules; the target page checks its own permissions.
/// Contract: SCRUM-841: the small answers of the shell that were controller actions (see the definitions <c>notification-open</c> and <c>document-open</c>, served by the file host): opening a notification (it is marked read, the user goes to its link) and opening a document on the details page of its own type.
/// </summary>
public sealed class ShellFunctions(INotificationService notifications, ICurrentUserService currentUser, PEMSDbContext context, PEMS.Application.Definitions.IDefinitionStore? definitions = null)
{
    // only a path of this site is followed (no open redirect); a notification of someone else is "not found" in the service
    [PEMS.Application.Common.PemsOperation("Shell", "OpenNotification")]
    public async Task<ShellRedirect> OpenNotificationAsync(int id)
    {
        if (currentUser.UserId is not { } userId) return new(false, "Sign in first.", "");
        var link = await notifications.OpenAsync(userId, id);
        return new(true, null, !string.IsNullOrWhiteSpace(link) && link.StartsWith('/') && !link.StartsWith("//") && !link.Contains('\\') ? link : "/p/notifications");   // SCRUM-731: the inbox is a definition page
    }

    [PEMS.Application.Common.PemsOperation("Shell", "OpenDocument")]
    public async Task<ShellRedirect> OpenDocumentAsync(int id)
    {
        // SCRUM-1250 (wave 2g): the page of each document type is the documentTargets of the module settings
        var targets = definitions is null ? null : await PEMS.Application.Definitions.ModuleSettings.NodesAsync(definitions, PEMS.Application.Definitions.ModuleSettings.DocumentTargets);
        var target = PEMS.Web.Helpers.DocumentLinks.Target(await context.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.DocumentId == id), targets);
        return target is not null ? new(true, null, target) : new(false, "Not found.", "");
    }
}
