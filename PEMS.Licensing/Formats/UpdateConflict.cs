using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PEMS.Licensing.Formats;

/// <summary>One place of the definitions or of a value list that the client and the product both changed since the version before. Nothing chooses for them: the
/// supplier does, with the client, and the next update file brings the choice (plan/adr/0018).</summary>
/// <param name="Place"><c>kind/key#/section/name</c>, or <c>reference-data/list#row</c>.</param>
/// <param name="Seal">The fingerprint of the client's part: a choice counts for this part only.</param>
/// <param name="Before">The three sides as json; null where the place was not there.</param>
/// <param name="Fields">Set where the sides hold rows: what is different by name. The values stay with the client, so there only one side can be chosen.</param>
public sealed record UpdateConflict(string Place, string Seal, string? Before, string? Client, string? Product, IReadOnlyList<string>? Fields = null)
{
    public static string SealOf(string? client) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(client ?? "")));
}

public enum ConflictChoice { Client, Product, Edited }

/// <summary>What was chosen for a <see cref="UpdateConflict"/>; <see cref="Content"/> is the json of an edited one.</summary>
public sealed record ConflictDecision(string Place, string Seal, ConflictChoice Choice, string? Content = null)
{
    public bool IsFor(UpdateConflict conflict) => conflict.Place == Place && conflict.Seal == Seal && (Choice != ConflictChoice.Edited || Content is not null && conflict.Fields is null);
}

/// <summary>A line of the checks of an update as the supplier reads it.</summary>
public sealed record ReportedCheck(string Key, string State, string Found, string? ToDo);

/// <summary>The last update, or an installation, that did not simply work: every check, every conflict, and the choices that were applied.</summary>
public sealed record ReportedAttempt(string? From, string? To, string Result, string? Fault, DateTimeOffset AtUtc, IReadOnlyList<ReportedCheck> Checks,
    IReadOnlyList<UpdateConflict> Conflicts, IReadOnlyList<ConflictDecision> Applied)
{
    /// <summary>The <see cref="Result"/> of an installation that stopped: nothing runs there.</summary>
    public const string NotInstalled = "NotInstalled";
}

/// <summary>Takes what a message of Windows or SQL Server may quote out of it: values of rows, names of people and servers, passwords.</summary>
public static partial class ReportText
{
    public static string Clean(string text) => Secret().Replace(Person().Replace(Folder().Replace(Value().Replace(text, "$1..."), "$1..."), "$1..."), "$1...");

    [GeneratedRegex(@"((?:duplicate key value is|truncated value:|(?:varchar|nvarchar|char|nchar) value)\s*)(?:\([^\r\n]*\)|'[^\r\n]*?'(?=\s|\.|$))", RegexOptions.IgnoreCase)]
    private static partial Regex Value();

    [GeneratedRegex(@"(\\Users\\)[^\\\r\n""']+", RegexOptions.IgnoreCase)]
    private static partial Regex Folder();

    [GeneratedRegex(@"((?:login failed for user|for user|for login|principal|user name)\s+)(?:'[^'\r\n]*'|""[^""\r\n]*"")", RegexOptions.IgnoreCase)]
    private static partial Regex Person();

    [GeneratedRegex(@"((?:password|pwd|user id|uid|data source|server|token|secret|key)\s*=\s*)[^;\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();
}
