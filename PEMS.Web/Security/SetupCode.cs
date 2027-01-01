using System.Security.Cryptography;
using System.Text;
using PEMS.Domain.Common;
using PEMS.Web.Configuration;

namespace PEMS.Web.Security;

public enum CodeAnswer { Right, Wrong, Wait }

/// <summary>The setup code of an installation without an administrator: made at the start, kept in memory and in one file that only the administrators of the
/// server and the account of the program may read. Whoever holds it may make the first administrator. It is never logged.</summary>
public sealed class SetupCode(DataFolders folders, IHostEnvironment environment, ILogger<SetupCode> log)
{
    public const string FileName = "setup-code.txt";
    public const int Attempts = 5;
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";   // no I and no O, which are read as digits
    private const int GroupSize = 5;

    private readonly Lock _lock = new();
    private volatile string? _code;
    private int _wrong;
    private DateTime _waitUntil;

    public string FilePath { get; } = Path.Combine(folders.Secrets ?? Path.Combine(environment.ContentRootPath, "App_Data"), FileName);

    /// <summary>An administrator is missing and the setup page answers.</summary>
    public bool IsOpen => _code is not null;

    /// <summary>A new code in a new file. Throws when the file cannot be written: without it nobody could go on.</summary>
    public void Opens()
    {
        var code = RandomNumberGenerator.GetString(Letters, 4 * GroupSize);
        PrivateFile.Write(FilePath, string.Join('-', code.Chunk(GroupSize).Select(g => new string(g))) + Environment.NewLine);
        _code = code;
        log.LogWarning("There is no administrator yet. Open the address of the program in a browser and enter the setup code of the file {File}.", FilePath);
    }

    /// <summary>The code is worth nothing any more and its file is gone.</summary>
    public void Closes()
    {
        _code = null;
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The file of the setup code could not be deleted; the code in it is not valid any more.");
        }
    }

    /// <summary>Compares in constant time. After <see cref="Attempts"/> wrong codes every answer is to wait, also for the right one.</summary>
    public CodeAnswer Check(string? typed)
    {
        lock (_lock)
        {
            if (_code is not { } code || Clock.UtcNow < _waitUntil) return CodeAnswer.Wait;
            var letters = new string((typed ?? "").Where(char.IsAsciiLetter).Select(char.ToUpperInvariant).ToArray());
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(letters), Encoding.ASCII.GetBytes(code)))
            {
                _wrong = 0;
                return CodeAnswer.Right;
            }
            if (++_wrong < Attempts) return CodeAnswer.Wrong;
            (_wrong, _waitUntil) = (0, Clock.UtcNow + Pause);
            return CodeAnswer.Wrong;
        }
    }
}
