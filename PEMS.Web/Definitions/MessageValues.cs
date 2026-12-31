using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// "show" of a save rule and of a reminder: values worked out for its text. It changes the text only, never what is refused or sent.

/// <summary>The <c>show</c> input: the named values of a message.</summary>
public static class MessageValues
{
    public const int Max = 5;
    public const string Property = "show";
    private static readonly System.Text.RegularExpressions.Regex Name = new("^[a-z][a-z0-9]{0,30}$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The names of an object that hold a text, each with its text.</summary>
    public static IReadOnlyDictionary<string, string> Parse(JsonNode? node)
        => (node as JsonObject ?? []).Where(p => Str(p.Value) is not null).ToDictionary(p => p.Key, p => Str(p.Value)!, StringComparer.Ordinal);

    public static void Validate(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject { Count: > 0 and <= Max } show)
            { errors.WrongType($"{at}/{Property}", $"show is an object of 1 to {Max} names, each with an expression."); return; }
        foreach (var (name, value) in show)
            if (!Name.IsMatch(name)) errors.InvalidName($"{at}/{Property}/{name}", "A name has small letters and digits only.");
            else if (Str(value) is not { Length: > 0 } text) errors.WrongType($"{at}/{Property}/{name}", "An expression is expected.");
            else errors.CheckExpression(text, roots, $"{at}/{Property}/{name}");
    }

    /// <summary>The value of each name as text, nothing for one that reads what <paramref name="hidden"/> names (<see cref="RefusalTexts.Worked"/>).</summary>
    public static Dictionary<string, object?> Of(IReadOnlyDictionary<string, string> show, IReadOnlyDictionary<string, object?> roots, DateTime now,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
        => show.ToDictionary(s => s.Key, s => (object?)RefusalTexts.Worked(s.Value, roots, now, hidden), StringComparer.Ordinal);
}
