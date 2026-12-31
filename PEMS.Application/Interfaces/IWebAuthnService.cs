namespace PEMS.Application.Interfaces;

/// <summary>PEMS never sees biometric data, only the assertion signed by the user's device. The options go to the browser as
/// JSON; the server keeps them for a few minutes and checks the signed answer against them, once.</summary>
public interface IWebAuthnService
{
    Task<string> GetRegistrationOptionsJsonAsync(int userId, string username, string displayName);

    Task<(bool Success, string? Error, int? CredentialDbId)> CompleteRegistrationAsync(
        int userId, string attestationResponseJson, string? nickname);

    Task<string?> GetAssertionOptionsJsonAsync(int userId);

    Task<(bool Success, string? Error, int? CredentialDbId)> CompleteAssertionAsync(int userId, string assertionResponseJson);

    Task<bool> HasAnyCredentialAsync(int userId);

    Task<List<(int Id, string? Nickname, DateTime CreatedDate, DateTime? LastUsedDate)>> GetCredentialsAsync(int userId);
}
