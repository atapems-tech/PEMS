using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Workspace;

/// <summary>The answer of an action of these pages: the error is a resource key.</summary>
public sealed record OperationResult(bool Success, string? ErrorKey);

/// <summary>One line of the chat with the engineering assistant.</summary>
public sealed record ChatRow(string Role, string Content, string CreatedDate);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module workspace: the operations of the area ChatAssistant, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-672: the chat assistant for the signed-in user (by user name), over IChatAssistantService.
/// Contract: The engineering chat assistant page as operations (SCRUM-672): the history of the signed-in user, a question and clearing the history.
/// </summary>
public sealed class ChatAssistantFunctions(IChatAssistantService service, PEMSDbContext context)
{
    [PEMS.Application.Common.PemsOperation("ChatAssistant", "History")]
    public async Task<List<ChatRow>> HistoryAsync(string userName)
        => (await service.GetHistoryAsync(await UserIds.FindAsync(context, userName) ?? 0)).Select(m => new ChatRow(m.Role, m.Content, m.CreatedDate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).ToList();

    [PEMS.Application.Common.PemsOperation("ChatAssistant", "Ask")]
    public async Task<OperationResult> AskAsync(string userName, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return new(false, "Chat_Err_Empty");
        await service.AskAsync(await UserIds.FindAsync(context, userName) ?? 0, message);
        return new(true, null);
    }

    [PEMS.Application.Common.PemsOperation("ChatAssistant", "Clear")]
    public async Task<OperationResult> ClearAsync(string userName)
    {
        await service.ClearHistoryAsync(await UserIds.FindAsync(context, userName) ?? 0);
        return new(true, null);
    }
}

internal static class UserIds
{
    public static async Task<int?> FindAsync(PEMSDbContext context, string userName)
        => string.IsNullOrEmpty(userName) ? null : await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync();
}
