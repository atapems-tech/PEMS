using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// SCRUM-1080: "show" of a save rule and of a reminder: values worked out for its text.
//   "show": { "found": "except(tokens(lower(values.body)), ['date', 'name'])" }, "message": { "en": "Unknown placeholder: {found}", "fa": "..." }
//   "show": { "days": "max(1, diffDays(today(), values['due-date']))" }, "message": { "en": "{number} is {days} day(s) late", "fa": "..." }
// Each name is an expression over the roots of its condition; a list is shown with commas, a value that cannot be worked out as an empty text. It changes the text only, never what is refused or sent.

/// <summary>The <c>show</c> input: the named values of a message.</summary>
public static class MessageValues
{
    public const int Max = 5;
    public const string Property = "show";
    private static readonly System.Text.RegularExpressions.Regex Name = new("^[a-z][a-z0-9]{0,30}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyDictionary<string, string> Parse(JsonNode? node)
        => (node as JsonObject ?? []).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal);

    public static void Validate(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject { Count: > 0 and <= Max } show) { errors.Add(new($"{at}/{Property}", "wrong-type", "Def_Err_Type", $"show is an object of 1 to {Max} names, each with an expression.")); return; }
        foreach (var (name, value) in show)
            if (!Name.IsMatch(name)) errors.Add(new($"{at}/{Property}/{name}", "invalid-name", "Def_Err_Key", "A name has small letters and digits only."));
            else if (EntityJson.Str(value) is not { Length: > 0 } text) errors.Add(new($"{at}/{Property}/{name}", "wrong-type", "Def_Err_Type", "An expression is expected."));
            else if (!ExpressionCompiler.TryCompile(text, out _, out var problem, roots)) errors.Add(new($"{at}/{Property}/{name}", problem!.Code, "Def_Err_Expression", problem.Message));
    }

    /// <summary>The value of each name as text.</summary>
    public static Dictionary<string, object?> Of(IReadOnlyDictionary<string, string> show, ExpressionContext context, IReadOnlyCollection<string> roots)
        => show.ToDictionary(s => s.Key, s =>
        {
            try
            {
                return (object?)(ExpressionCompiler.Compile(s.Value, roots).Evaluate(context) switch
                {
                    string text => text,
                    System.Collections.IEnumerable list => string.Join(", ", list.Cast<object?>().Select(EntityJson.Show)),
                    var value => EntityJson.Show(value) ?? "",
                });
            }
            catch (ExpressionException) { return ""; }
        }, StringComparer.Ordinal);
}
