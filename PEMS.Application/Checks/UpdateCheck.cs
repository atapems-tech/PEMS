using PEMS.UI.Abstractions;

namespace PEMS.Application.Checks;

/// <summary>A line of the checks of an update. Its name goes along, because the program that shows it may be older than the one that made it.</summary>
public static class UpdateCheck
{
    public const string Group = "update";

    public static ServerCheck Good(string check, params object?[] values) => Named(check, ServerCheck.Good(Group, Key(check), values));
    public static ServerCheck Note(string check, params object?[] values) => Named(check, ServerCheck.Note(Group, Key(check), values));
    public static ServerCheck Stop(string check, params object?[] values) => Named(check, ServerCheck.Stop(Group, Key(check), values));

    /// <summary>Something that says by itself what was found and what to do.</summary>
    public static ServerCheck Stop(string check, TranslatableText found) => Named(check, new ServerCheck(Group, Key(check), CheckState.Stop, found));

    /// <summary>It could not be looked at, because of another one.</summary>
    public static ServerCheck Open(string check, string because)
        => Named(check, new ServerCheck(Group, Key(check), CheckState.Open, DefaultTexts.Format(ServerCheck.Prefix + "update.open", Name(because))));

    private static string Key(string check) => $"{Group}.{check}";
    private static TranslatableText Name(string check) => DefaultTexts.Text($"{ServerCheck.Prefix}{Key(check)}");
    private static ServerCheck Named(string check, ServerCheck line) => line with { Name = Name(check) };
}
