using System.Text;
using PEMS.Domain.Common;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Installing;

/// <summary>A reason to stop that the person in front of the installer reads in their language.</summary>
public sealed class InstallStop(TranslatableText told) : Exception(DefaultTexts.In(told, "en"))
{
    public InstallStop(string text, params object?[] with) : this(DefaultTexts.Format(text, with)) { }

    public TranslatableText Told => told;

    public static TranslatableText Of(Exception ex) => ex is InstallStop stop ? stop.Told : TranslatableText.Literal(ex.Message);
}

/// <summary>What an installation does, for the person who watches, in their language, and in English for the log file, which has each line at once. A secret of
/// the answers is never in it.</summary>
/// <param name="folder">Where install.log belongs; until the folder is there, and when it never comes, the lines go to the temporary files at the end.</param>
public sealed class InstallLog(TextWriter screen, IEnumerable<string> secrets, string? folder = null, string language = "en")
{
    private readonly string[] _secrets = [.. secrets.Where(s => s.Length > 0)];
    private readonly StringBuilder _waiting = new();

    private string Place => Path.Combine(Directory.Exists(folder) ? folder : Path.GetTempPath(), "install.log");

    /// <summary>The step that is going on, or that stopped.</summary>
    public TranslatableText? Step { get; private set; }

    public void Begins(int step, int of, TranslatableText what) => Say(Step = DefaultTexts.Format("install.step", step, of, what));

    public void Say(string text, params object?[] with) => Say(DefaultTexts.Format(text, with));

    public void Say(TranslatableText told)
    {
        Show(told);
        _waiting.AppendLine($"{Clock.Now:yyyy-MM-dd HH:mm:ss} {In(told, "en")}");
        if (Directory.Exists(folder)) Keep();
    }

    /// <summary>Only for the person who watches. A Persian line says that it reads from the right, or a path in it would stand at the wrong end.</summary>
    public void Show(TranslatableText told) => screen.WriteLine((language == "fa" ? "\u202B" : "") + In(told, language));

    /// <summary>The text as this person reads it.</summary>
    public string In(TranslatableText told) => In(told, language);

    /// <summary>Writes what waits to install.log and says where that is.</summary>
    public string Keep()
    {
        var file = Place;
        File.AppendAllText(file, _waiting.ToString());
        _waiting.Clear();
        return file;
    }

    /// <summary>The line without the secrets of the answers.</summary>
    public string Without(string line) => _secrets.Aggregate(line, (text, secret) => text.Replace(secret, "***", StringComparison.Ordinal));

    private string In(TranslatableText told, string language) => Without(DefaultTexts.In(told, language));
}
