namespace PEMS.Application.Interfaces;

/// <summary>PEMS never sees biometric data, only the assertion signed by the user's device. The options go to the browser and back as JSON, without a session
/// on the server; they hold the one-time challenge that the Fido2 library checks, which guards against a replay.</summary>
public interface IWebAuthnService
{
    Task<string> GetRegistrationOptionsJsonAsync(int userId, string username, string displayName);

    Task<(bool Success, string? Error, int? CredentialDbId)> CompleteRegistrationAsync(
        int userId, string attestationResponseJson, string optionsJson, string? nickname);

    Task<string?> GetAssertionOptionsJsonAsync(int userId);

    Task<(bool Success, string? Error, int? CredentialDbId)> CompleteAssertionAsync(
        int userId, string assertionResponseJson, string optionsJson);

    Task<bool> HasAnyCredentialAsync(int userId);

    Task<List<(int Id, string? Nickname, DateTime CreatedDate, DateTime? LastUsedDate)>> GetCredentialsAsync(int userId);
}
