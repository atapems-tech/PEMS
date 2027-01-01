using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>WebAuthn and passkeys with Fido2NetLib on the server. PEMS sees and keeps only CredentialId, PublicKey and SignCount, never biometric data. An
/// answer is checked against the options <see cref="PasskeyChallenges"/> kept, and the SignCount of the library is compared.</summary>
public class WebAuthnService : IWebAuthnService
{
    private readonly IFido2 _fido2;
    private readonly PEMSDbContext _context;
    private readonly PasskeyChallenges _challenges;
    private readonly ILogger<WebAuthnService> _log;

    public WebAuthnService(IFido2 fido2, PEMSDbContext context, PasskeyChallenges challenges, ILogger<WebAuthnService> log)
    {
        _fido2 = fido2;
        _context = context;
        _challenges = challenges;
        _log = log;
    }

    public async Task<string> GetRegistrationOptionsJsonAsync(int userId, string username, string displayName)
    {
        var existingCredentials = await _context.WebAuthnCredentials
            .Where(x => x.UserId == userId && x.IsActive)
            .ToListAsync();

        var excludeCredentials = existingCredentials
            .Select(c => new PublicKeyCredentialDescriptor(c.CredentialId))
            .ToList();

        var fidoUser = new Fido2User
        {
            Name = username,
            DisplayName = displayName,
            Id = Encoding.UTF8.GetBytes(userId.ToString())
        };

        var options = _fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = fidoUser,
            ExcludeCredentials = excludeCredentials,
            AuthenticatorSelection = AuthenticatorSelection.Default,
            AttestationPreference = AttestationConveyancePreference.None
        });

        return Kept(PasskeyUse.Register, userId, options.Challenge, options.ToJson());
    }

    public async Task<(bool Success, string? Error, int? CredentialDbId)> CompleteRegistrationAsync(
        int userId, string attestationResponseJson, string? nickname)
    {
        try
        {
            var attestationResponse = JsonSerializer.Deserialize<AuthenticatorAttestationRawResponse>(attestationResponseJson);
            if (attestationResponse == null) return (false, Say("passkey.responseInvalid"), null);

            if (_challenges.Take(PasskeyUse.Register, userId, attestationResponse.Response?.ClientDataJson) is not { } optionsJson)
                return (false, Say("passkey.expired"), null);
            var originalOptions = CredentialCreateOptions.FromJson(optionsJson);

            var result = await _fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = attestationResponse,
                OriginalOptions = originalOptions,
                IsCredentialIdUniqueToUserCallback = async (p, ct) =>
                {
                    var exists = await _context.WebAuthnCredentials.AnyAsync(x => x.CredentialId == p.CredentialId, ct);
                    return !exists;
                }
            });

            var credential = new WebAuthnCredential
            {
                UserId = userId,
                CredentialId = result.Id,
                PublicKey = result.PublicKey,
                SignCount = result.SignCount,
                AAGUID = result.AaGuid.ToString(),
                Nickname = nickname,
                IsActive = true
            };

            await _context.WebAuthnCredentials.AddAsync(credential);
            if (await _context.Users.FindAsync(userId) is { MfaEnrollmentRequired: true } recovered) recovered.MfaEnrollmentRequired = false;
            await _context.SaveChangesAsync();

            return (true, null, credential.WebAuthnCredentialId);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The registration of a passkey failed.");
            return (false, Say("passkey.registrationFailed"), null);
        }
    }

    public async Task<string?> GetAssertionOptionsJsonAsync(int userId)
    {
        var credentials = await _context.WebAuthnCredentials
            .Where(x => x.UserId == userId && x.IsActive)
            .ToListAsync();

        if (credentials.Count == 0) return null;

        var allowedCredentials = credentials
            .Select(c => new PublicKeyCredentialDescriptor(c.CredentialId))
            .ToList();

        var options = _fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = allowedCredentials,
            UserVerification = UserVerificationRequirement.Preferred
        });

        return Kept(PasskeyUse.Confirm, userId, options.Challenge, options.ToJson());
    }

    private string Kept(PasskeyUse use, int userId, byte[] challenge, string optionsJson)
    {
        _challenges.Keep(use, userId, challenge, optionsJson);
        return optionsJson;
    }

    public async Task<(bool Success, string? Error, int? CredentialDbId)> CompleteAssertionAsync(
        int userId, string assertionResponseJson)
    {
        try
        {
            var assertionResponse = JsonSerializer.Deserialize<AuthenticatorAssertionRawResponse>(assertionResponseJson);
            if (assertionResponse == null) return (false, Say("passkey.responseInvalid"), null);

            if (_challenges.Take(PasskeyUse.Confirm, userId, assertionResponse.Response?.ClientDataJson) is not { } optionsJson)
                return (false, Say("passkey.expired"), null);
            var originalOptions = AssertionOptions.FromJson(optionsJson);

            var storedCredential = await _context.WebAuthnCredentials
                .FirstOrDefaultAsync(x => x.UserId == userId && x.IsActive && x.CredentialId == assertionResponse.RawId);
            if (storedCredential == null)
                return (false, Say("passkey.noneOfUser"), null);

            var result = await _fido2.MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = assertionResponse,
                OriginalOptions = originalOptions,
                StoredPublicKey = storedCredential.PublicKey,
                StoredSignatureCounter = storedCredential.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (p, ct) =>
                    Task.FromResult(Encoding.UTF8.GetString(p.UserHandle) == userId.ToString())
            });

            storedCredential.SignCount = result.SignCount;
            storedCredential.LastUsedDate = Clock.Now;
            await _context.SaveChangesAsync();

            return (true, null, storedCredential.WebAuthnCredentialId);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The verification of a passkey failed.");
            return (false, Say("passkey.verificationFailed"), null);
        }
    }

    public async Task<bool> HasAnyCredentialAsync(int userId) =>
        await _context.WebAuthnCredentials.AnyAsync(x => x.UserId == userId && x.IsActive);

    public async Task<List<(int Id, string? Nickname, DateTime CreatedDate, DateTime? LastUsedDate)>> GetCredentialsAsync(int userId)
    {
        var creds = await _context.WebAuthnCredentials
            .Where(x => x.UserId == userId && x.IsActive)
            .OrderByDescending(x => x.CreatedDate)
            .ToListAsync();
        return creds.Select(c => (c.WebAuthnCredentialId, c.Nickname, c.CreatedDate, c.LastUsedDate)).ToList();
    }
}
