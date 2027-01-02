namespace PEMS.Application.Common;

/// <summary>The ways to recover an administrator account.</summary>
public static class RecoveryMethods
{
    public const string SecondAdminReset = "SecondAdminReset";

    public const string RecoveryCode = "RecoveryCode";

    public const string BreakGlass = "BreakGlass";

    public const string VendorToken = "VendorToken";

    public const string AdminConsole = "AdminConsole";

    /// <summary>A request for help from the page of the forgotten password; the password is not changed by it.</summary>
    public const string ForgotPassword = "ForgotPassword";

    /// <summary>The code of the setup page, which makes the first administrator of a new installation.</summary>
    public const string SetupCode = "SetupCode";
    public const string Licence = "Licence";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { SecondAdminReset, RecoveryCode, BreakGlass, VendorToken,
        AdminConsole, ForgotPassword, SetupCode, Licence };

    public static bool IsKnown(string? method) => method != null && All.Contains(method);
}

public static class RecoveryEventTypes
{
    public const string AdminRecovery = "AdminRecovery";

    /// <summary>A user of any role asked for help with a forgotten password.</summary>
    public const string PasswordHelp = "PasswordHelp";

    /// <summary>The first administrator of a new installation was made, or somebody tried to.</summary>
    public const string FirstAdministrator = "FirstAdministrator";
}

public static class RecoveryResults
{
    public const string Success = "Success";
    public const string Failure = "Failure";
}

/// <summary>The fixed codes of why a recovery failed.</summary>
public static class RecoveryFailureReasons
{
    public const string InvalidCode = "InvalidCode";
    public const string LicenceRefused = "LicenceRefused";
    public const string SelfResetNotAllowed = "SelfResetNotAllowed";
    public const string TargetNotAdmin = "TargetNotAdmin";
    public const string ActorNotAdmin = "ActorNotAdmin";
    public const string UnknownTarget = "UnknownTarget";
    public const string NetworkNotAllowed = "NetworkNotAllowed";
    public const string WindowClosed = "WindowClosed";
    public const string RateLimited = "RateLimited";
    public const string TokenInvalid = "TokenInvalid";
    public const string PasswordRejected = "PasswordRejected";
    public const string SessionRevocationFailed = "SessionRevocationFailed";
    public const string Other = "Other";

    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        InvalidCode, LicenceRefused, SelfResetNotAllowed, TargetNotAdmin, ActorNotAdmin, UnknownTarget, NetworkNotAllowed, WindowClosed,
        RateLimited, TokenInvalid, PasswordRejected, SessionRevocationFailed, Other
    };

    public static string Normalize(string? reason) => reason != null && Known.Contains(reason) ? reason : Other;
}

/// <summary>Rules for recording a recovery event: shortened fields and one spelling of an IP address.</summary>
public static class RecoveryEventRules
{
    public const int MaxNameLength = 256;
    public const int MaxIpLength = 64;

    public static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length <= max ? t : t[..max];
    }

    public static string? NormalizeIp(string? ip)
    {
        var t = Trim(ip, MaxIpLength);
        if (t != null && t.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase) && t.IndexOf('.') > 0) t = t["::ffff:".Length..];
        return t;
    }
}
