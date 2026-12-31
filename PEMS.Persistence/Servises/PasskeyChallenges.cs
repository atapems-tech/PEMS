using System.Buffers.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace PEMS.Persistence.Services;

/// <summary>What a passkey is asked for: to be registered, or to confirm.</summary>
public enum PasskeyUse { Register, Confirm }

/// <summary>The challenges the browser was given, kept on the server for a few minutes. The signed answer of the browser names its challenge; the options are
/// taken here by it, for the same user and use, and only once. So several open pages of one user do not disturb each other.</summary>
public sealed class PasskeyChallenges(IMemoryCache cache)
{
    public static readonly TimeSpan Lives = TimeSpan.FromMinutes(5);

    private readonly Lock _taking = new();

    public void Keep(PasskeyUse use, int userId, byte[] challenge, string optionsJson)
        => cache.Set(new Kept(use, userId, Base64Url.EncodeToString(challenge)), optionsJson, Lives);

    /// <summary>The options of the challenge in <paramref name="clientData"/> (the signed clientDataJSON); null when it is unknown, too old or used.</summary>
    public string? Take(PasskeyUse use, int userId, byte[]? clientData)
    {
        if (ChallengeOf(clientData) is not { } challenge) return null;
        var kept = new Kept(use, userId, challenge);
        lock (_taking)
        {
            var optionsJson = cache.Get<string>(kept);
            cache.Remove(kept);
            return optionsJson;
        }
    }

    private static string? ChallengeOf(byte[]? clientData)
    {
        if (clientData is null) return null;
        try
        {
            using var said = JsonDocument.Parse(clientData);
            return said.RootElement.ValueKind == JsonValueKind.Object && said.RootElement.TryGetProperty("challenge", out var challenge)
                && challenge.ValueKind == JsonValueKind.String ? challenge.GetString()!.TrimEnd('=') : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Kept(PasskeyUse Use, int UserId, string Challenge);
}
