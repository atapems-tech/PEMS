using System.Globalization;

namespace PEMS.UI.Components;

/// <summary>A box placed on the diagram: its centre, size and label lines.</summary>
public sealed record PlacedBox(DiagramNode Node, double X, double Y, double Width, double Height, IReadOnlyList<string> Lines);

/// <summary>An arrow placed on the diagram: the SVG path and the point of its label.</summary>
public sealed record PlacedLink(DiagramLink Link, string Path, double LabelX, double LabelY);

/// <summary>A layer band placed on the diagram: its top, height and title point.</summary>
public sealed record PlacedLayer(DiagramLayer Layer, double Top, double Height, double TitleX);

/// <summary>
/// SCRUM-1010: the geometry of <see cref="PemsLayeredDiagram"/>, worked out on the server: a fixed width, one band per layer, the boxes of a layer spread
/// evenly, the layer titles on the start side, and each arrow a curve from the edge of one box to the edge of the other (down, up, or sideways within a
/// layer). Right to left mirrors every x.
/// </summary>
public static class LayeredDiagramLayout
{
    public const double Width = 1000, LayerHeight = 120, TitleWidth = 170, Gap = 16, BoxHeight = 64, MaxBoxWidth = 200, LineHeight = 16;
    private const int MaxLines = 3;

    public sealed record Result(IReadOnlyList<PlacedLayer> Layers, IReadOnlyList<PlacedBox> Boxes, IReadOnlyList<PlacedLink> Links, double Height);

    public static Result Compute(LayeredDiagramOptions o, bool rtl)
    {
        double X(double x) => rtl ? Width - x : x;
        var layers = new List<PlacedLayer>();
        var boxes = new List<PlacedBox>();
        var areaStart = TitleWidth + Gap;
        var areaWidth = Width - areaStart - Gap;
        for (var i = 0; i < o.Layers.Count; i++)
        {
            var layer = o.Layers[i];
            var top = i * LayerHeight;
            layers.Add(new PlacedLayer(layer, top, LayerHeight, X(Gap)));
            var nodes = o.Nodes.Where(n => n.Layer == layer.Key).ToList();
            if (nodes.Count == 0) continue;
            var slot = areaWidth / nodes.Count;
            var w = Math.Min(MaxBoxWidth, slot - Gap);
            for (var k = 0; k < nodes.Count; k++)
                boxes.Add(new PlacedBox(nodes[k], X(areaStart + slot * (k + 0.5)), top + LayerHeight / 2, w, BoxHeight, Wrap(nodes[k].Label, w)));
        }
        var byId = boxes.GroupBy(b => b.Node.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var links = new List<PlacedLink>();
        foreach (var link in o.Links)
        {
            if (!byId.TryGetValue(link.From, out var a) || !byId.TryGetValue(link.To, out var b) || ReferenceEquals(a, b)) continue;
            double x1, y1, x2, y2;
            string path;
            if (Math.Abs(a.Y - b.Y) < 1)
            {
                // within a layer: from the side of one box to the facing side of the other, bowed above the boxes
                var dir = b.X > a.X ? 1 : -1;
                x1 = a.X + dir * a.Width / 2; y1 = a.Y; x2 = b.X - dir * b.Width / 2; y2 = b.Y;
                var bow = a.Y - a.Height / 2 - 14;
                path = $"M {N(x1)} {N(y1)} C {N(x1)} {N(bow)}, {N(x2)} {N(bow)}, {N(x2)} {N(y2)}";
                links.Add(new PlacedLink(link, path, (x1 + x2) / 2, bow));
                continue;
            }
            var down = b.Y > a.Y;
            x1 = a.X; y1 = a.Y + (down ? 1 : -1) * a.Height / 2;
            x2 = b.X; y2 = b.Y - (down ? 1 : -1) * b.Height / 2;
            var mid = (y1 + y2) / 2;
            path = $"M {N(x1)} {N(y1)} C {N(x1)} {N(mid)}, {N(x2)} {N(mid)}, {N(x2)} {N(y2)}";
            links.Add(new PlacedLink(link, path, (x1 + x2) / 2, mid));
        }
        return new Result(layers, boxes, links, Math.Max(1, o.Layers.Count) * LayerHeight);
    }

    /// <summary>The label in lines that fit the box (about 7 pixels a character at the diagram's font), the last one ending with an ellipsis when it is
    /// cut.</summary>
    public static IReadOnlyList<string> Wrap(string text, double width)
    {
        var max = Math.Max(6, (int)((width - 12) / 7));
        var lines = new List<string>();
        var line = "";
        foreach (var word in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word.Length > max ? word[..(max - 1)] + "…" : word;
            if (line.Length == 0) line = w;
            else if (line.Length + 1 + w.Length <= max) line += " " + w;
            else { lines.Add(line); line = w; }
        }
        if (line.Length > 0) lines.Add(line);
        if (lines.Count > MaxLines)
        {
            var last = lines[MaxLines - 1];
            lines = lines.Take(MaxLines - 1).Append(last.Length >= max ? last[..(max - 1)] + "…" : last + "…").ToList();
        }
        return lines;
    }

    public static string N(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
}
