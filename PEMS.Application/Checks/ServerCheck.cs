using System.Globalization;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Checks;

/// <summary>Good; note: it works, but somebody should know; open: it could not be looked at, because something before it is not right; stop: the program is not
/// installed, updated or started with it.</summary>
public enum CheckState { Good, Note, Open, Stop }

/// <summary>One line of the checks of a server: what was looked at, how it stands, what was found and what to do about it. The texts are the engine texts
/// <c>environment.{key}.{variant}</c> and, for what is not good, <c>environment.{key}.{variant}.do</c>.</summary>
/// <param name="Name">What was looked at, where the page names it instead of its group.</param>
public sealed record ServerCheck(string Group, string Key, CheckState State, TranslatableText Found, TranslatableText? ToDo = null,
    TranslatableText? Name = null)
{
    public const string Prefix = "environment.";

    public static ServerCheck Good(string group, string key, params object?[] values) => new(group, key, CheckState.Good, Text($"{key}.good", values));
    public static ServerCheck Note(string group, string key, params object?[] values) => NotGood(group, key, CheckState.Note, "note", values);
    public static ServerCheck Stop(string group, string key, params object?[] values) => NotGood(group, key, CheckState.Stop, "stop", values);

    /// <summary>What stops, each with what to do, in the language of the reader: the reason of a refusal. Null when nothing stops.</summary>
    public static string? Refusal(IEnumerable<ServerCheck> checks)
        => string.Join(" ", checks.Where(c => c.State == CheckState.Stop)
            .Select(c => c.ToDo is null ? In(c.Found) : $"{In(c.Found)} {In(c.ToDo)}")) is { Length: > 0 } reason ? reason : null;

    private static string In(TranslatableText text) => text.Resolve(CultureInfo.CurrentUICulture, "en");

    private static ServerCheck NotGood(string group, string key, CheckState state, string variant, object?[] values)
        => new(group, key, state, Text($"{key}.{variant}", values), Text($"{key}.{variant}.do", values));

    private static TranslatableText Text(string key, object?[] values) => DefaultTexts.Format(Prefix + key, values);
}
