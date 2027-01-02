using System.Security.Cryptography;
using System.Text;
using PEMS.Domain.Common;
using PEMS.Licensing;
using PEMS.Web.Configuration;

namespace PEMS.Web.Security;

public enum CodeAnswer { Right, Wrong, Wait }

/// <summary>The setup of an installation without an administrator: open from a start that finds no user until the first one is made. Who may make that user:
/// where the licence is checked, whoever has the licence file for the key of this installation; else (development, demo, staging) whoever can read the setup
/// code, which each start makes anew. What the installer shows on its last page, the key or the code, lies in one file that only the administrators of the
/// server and the account of the program may read. The code is never logged.</summary>
public sealed class SetupCode(DataFolders folders, IHostEnvironment environment, LicensingSettings licensing, ILogger<SetupCode> log)
{
    public const string FileName = "setup-code.txt", KeyFileName = "licence-key.txt";
    public const int Attempts = 5;
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";   // no I and no O, which are read as digits
    private const int GroupSize = 5;

    private readonly Lock _lock = new();
    private string? _code;
    private volatile bool _open;
    private int _wrong;
    private DateTime _waitUntil;

    /// <summary>The licence file opens the setup; there is no code.</summary>
    public bool ByLicence => licensing.Enforce;

    public string FilePath { get; } = Path.Combine(folders.Secrets ?? Path.Combine(environment.ContentRootPath, "App_Data"),
        licensing.Enforce ? KeyFileName : FileName);

    /// <summary>An administrator is missing and the setup page answers.</summary>
    public bool IsOpen => _open;

    /// <summary>Opens the setup and writes the file. Throws when it cannot be written: without a code nobody could go on.</summary>
    /// <param name="key">The key of this installation, where the licence opens the setup.</param>
    public void Opens(string? key = null)
    {
        _code = ByLicence ? null : RandomNumberGenerator.GetString(Letters, 4 * GroupSize);
        PrivateFile.Write(FilePath, (_code is null ? key : string.Join('-', _code.Chunk(GroupSize).Select(g => new string(g)))) + Environment.NewLine);
        _open = true;
        log.LogWarning("There is no administrator yet. Open the address of the program in a browser; what its page asks for is in the file {File}.", FilePath);
    }

    /// <summary>The code is worth nothing any more and the file is gone.</summary>
    public void Closes()
    {
        (_open, _code) = (false, null);
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The file {File} could not be deleted; it opens nothing any more.", FilePath);
        }
    }

    /// <summary>Compares in constant time. After <see cref="Attempts"/> wrong codes or licence files every answer is to wait, also for the right one.</summary>
    public CodeAnswer Check(string? typed)
    {
        var letters = new string((typed ?? "").Where(char.IsAsciiLetter).Select(char.ToUpperInvariant).ToArray());
        return _code is { } code ? Counts(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(letters), Encoding.ASCII.GetBytes(code))) : CodeAnswer.Wait;
    }

    /// <summary>Too many attempts were wrong: nobody is let in until the pause is over.</summary>
    public bool Waits { get { lock (_lock) return Clock.UtcNow < _waitUntil; } }

    /// <summary>Counts one attempt with a code or a licence file.</summary>
    public CodeAnswer Counts(bool right)
    {
        lock (_lock)
        {
            if (Clock.UtcNow < _waitUntil) return CodeAnswer.Wait;
            if (right) _wrong = 0;
            else if (++_wrong >= Attempts) (_wrong, _waitUntil) = (0, Clock.UtcNow + Pause);
            return right ? CodeAnswer.Right : CodeAnswer.Wrong;
        }
    }
}
