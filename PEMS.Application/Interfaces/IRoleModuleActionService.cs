namespace PEMS.Application.Interfaces;

public interface IRoleModuleActionService
{
    Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action);
}
