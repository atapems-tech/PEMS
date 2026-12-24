namespace PEMS.Application.Interfaces;

public interface IChatAssistantService
{
    Task<string> AskAsync(int userId, string question);
}
