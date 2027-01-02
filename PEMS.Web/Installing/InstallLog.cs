using System.Text;
using PEMS.Domain.Common;

namespace PEMS.Web.Installing;

/// <summary>What an installation did, for the person who watches and for the log file; a secret of the answers is never in it.</summary>
public sealed class InstallLog(TextWriter screen, IEnumerable<string> secrets)
{
    private readonly string[] _secrets = [.. secrets.Where(s => s.Length > 0)];
    private readonly StringBuilder _all = new();

    public void Say(string line)
    {
        foreach (var secret in _secrets) line = line.Replace(secret, "***", StringComparison.Ordinal);
        screen.WriteLine(line);
        _all.AppendLine($"{Clock.Now:yyyy-MM-dd HH:mm:ss} {line}");
    }

    /// <summary>Only for the person who watches.</summary>
    public void Show(string line) => screen.WriteLine(line);

    /// <summary>Adds the lines to install.log of the folder, or of the temporary files while the folder is not there.</summary>
    public string Keep(string? folder)
    {
        var file = Path.Combine(Directory.Exists(folder) ? folder : Path.GetTempPath(), "install.log");
        File.AppendAllText(file, _all.ToString());
        return file;
    }
}
