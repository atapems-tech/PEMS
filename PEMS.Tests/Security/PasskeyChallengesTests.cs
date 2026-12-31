using System.Buffers.Text;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using PEMS.Persistence.Services;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-1469: the options of a passkey are kept on the server and taken once, by the challenge the browser signed.</summary>
public sealed class PasskeyChallengesTests
{
    private sealed class HandClock : ISystemClock { public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 31, 8, 0, 0, TimeSpan.Zero); }

    private readonly HandClock _clock = new();
    private readonly PasskeyChallenges _challenges;

    public PasskeyChallengesTests() => _challenges = new PasskeyChallenges(new MemoryCache(new MemoryCacheOptions { Clock = _clock }));

    private static readonly byte[] First = [1, 2, 3, 250], Second = [9, 8, 7, 251];

    private static byte[] Signed(byte[] challenge)
        => Encoding.UTF8.GetBytes($$"""{ "type": "webauthn.get", "challenge": "{{Base64Url.EncodeToString(challenge)}}", "origin": "https://pems.test" }""");

    [Fact]
    public void An_answer_finds_its_options_once()
    {
        _challenges.Keep(PasskeyUse.Confirm, 5, First, "first");
        Assert.Equal("first", _challenges.Take(PasskeyUse.Confirm, 5, Signed(First)));
        Assert.Null(_challenges.Take(PasskeyUse.Confirm, 5, Signed(First)));
    }

    [Fact]
    public void Two_open_pages_of_one_user_do_not_disturb_each_other()
    {
        _challenges.Keep(PasskeyUse.Confirm, 5, First, "first");
        _challenges.Keep(PasskeyUse.Confirm, 5, Second, "second");
        Assert.Equal("first", _challenges.Take(PasskeyUse.Confirm, 5, Signed(First)));
        Assert.Equal("second", _challenges.Take(PasskeyUse.Confirm, 5, Signed(Second)));
    }

    [Fact]
    public void Another_user_another_use_and_an_old_challenge_find_nothing()
    {
        _challenges.Keep(PasskeyUse.Confirm, 5, First, "first");
        Assert.Null(_challenges.Take(PasskeyUse.Confirm, 6, Signed(First)));
        Assert.Null(_challenges.Take(PasskeyUse.Register, 5, Signed(First)));
        _clock.UtcNow += PasskeyChallenges.Lives + TimeSpan.FromSeconds(1);
        Assert.Null(_challenges.Take(PasskeyUse.Confirm, 5, Signed(First)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no json")]
    [InlineData("[1]")]
    [InlineData("{ \"challenge\": 7 }")]
    public void An_answer_that_names_no_challenge_finds_nothing(string? said)
        => Assert.Null(_challenges.Take(PasskeyUse.Confirm, 5, said is null ? null : Encoding.UTF8.GetBytes(said)));
}
