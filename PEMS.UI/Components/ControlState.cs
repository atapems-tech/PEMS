namespace PEMS.UI.Components;

/// <summary>Which control the page draws: a text-like input or a check box / radio / switch input.</summary>
public enum ControlKind { Text, Check }

/// <summary>Inputs of the bare form controls (<c>pems-input</c>; SCRUM-1218 removed pems-select and pems-textarea, a field is pems-field). The control
/// only: the label, the layout and the error text stay in the page.</summary>
public sealed record ControlOptions
{
    public ControlKind Kind { get; init; } = ControlKind.Text;
    public Size Size { get; init; } = Size.Medium;
    /// <summary>Extra classes the page needs on the control (layout helpers, a script hook such as <c>pems-employee-search</c>).</summary>
    public string? Css { get; init; }
}

/// <summary>The Bootstrap classes of a bare form control, computed from the inputs. Plain C#, unit-testable without rendering.</summary>
public static class ControlState
{
    public static string Css(ControlOptions o)
    {
        var css = o.Kind switch
        {
            ControlKind.Check => "form-check-input",
            _ => "form-control" + (o.Size == Size.Small ? " form-control-sm" : o.Size == Size.Large ? " form-control-lg" : "")
        };
        return string.IsNullOrWhiteSpace(o.Css) ? css : css + " " + o.Css.Trim();
    }
}
