namespace PEMS.UI.Components;

/// <summary>A box or a step in its place: the centre and the size.</summary>
public sealed record PlacedPart(string Key, double X, double Y, double Width, double Height)
{
    public double Left => X - Width / 2;
    public double Top => Y - Height / 2;
}

/// <summary>A step in its place, once for each direction it goes: its label and the lines through it (the last one ends at the box it leads to).</summary>
public sealed record PlacedStep(StepArrow Step, PlacedPart Label, IReadOnlyList<string> Lines, string Arrow);

/// <summary>
/// SCRUM-1419: the places of a <see cref="PemsStepDiagram"/>. The boxes stand in rows by how many steps they are away from the first one; between two rows is a row of step labels, a label right before the
/// box it leads to (below that box for a step that goes back). A line that passes a row gets a place of its own in it, so it crosses no box. The order in a row follows the neighbours, then every part moves
/// as near to its neighbours as the widths allow. The drawing is as large as it needs to be. Pure; right to left mirrors every x.
/// </summary>
public static class StepDiagramLayout
{
    public const double BoxWidth = 176, BoxHeight = 58, LabelHeight = 30, RowGap = 24, Gap = 26, Margin = 20;
    private const double LineWidth = 10, MaxLabelWidth = 190, Port = 16;
    private const int Rounds = 12;

    public sealed record Result(IReadOnlyList<PlacedPart> Boxes, IReadOnlyList<PlacedStep> Steps, double Width, double Height);

    /// <summary>A box, a label or a place a line passes through, in its row; the neighbours are in the rows next to it.</summary>
    private sealed class Part(string key, int row, double width)
    {
        public string Key { get; } = key;
        public int Row { get; } = row;
        public double Width { get; } = width;
        public double X { get; set; }
        public List<Part> Above { get; } = [];
        public List<Part> Below { get; } = [];
        public IEnumerable<Part> Near => Above.Concat(Below);
    }

    /// <summary>One direction of a step: its label, the boxes it leaves with the place they join, and the box it reaches.</summary>
    private sealed record Way(StepArrow Step, Part Label, List<(Part From, Part Joins)> Joins, List<Part> Passes, Part To);

    public static Result Compute(StepDiagramOptions options, bool rtl)
    {
        var boxes = options.Boxes.DistinctBy(b => b.Key).ToList();
        if (boxes.Count == 0) return new Result([], [], 0, 0);
        var rowOf = Rows(boxes, options.Steps);
        var parts = boxes.ToDictionary(b => b.Key, b => new Part(b.Key, 2 * rowOf[b.Key], BoxWidth), StringComparer.Ordinal);
        var all = parts.Values.ToList();
        var ways = options.Steps.Where(s => parts.ContainsKey(s.To)).SelectMany(s => Ways(s, parts, all)).ToList();
        var rows = all.GroupBy(p => p.Row).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        Order(rows);
        Spread(rows);
        return Place(options, rows, parts, ways, rtl);
    }

    /// <summary>The row of every box: its distance from the first one; what no step reaches stands in a last row.</summary>
    private static Dictionary<string, int> Rows(List<StepBox> boxes, IReadOnlyList<StepArrow> steps)
    {
        var first = (boxes.FirstOrDefault(b => b.First) ?? boxes[0]).Key;
        var known = boxes.Select(b => b.Key).ToHashSet(StringComparer.Ordinal);
        var row = new Dictionary<string, int>(StringComparer.Ordinal) { [first] = 0 };
        var next = new Queue<string>([first]);
        while (next.TryDequeue(out var at))
            foreach (var to in steps.Where(s => s.From.Contains(at) && known.Contains(s.To) && row.TryAdd(s.To, row[at] + 1)).Select(s => s.To).ToList()) next.Enqueue(to);
        var last = row.Values.Max() + 1;
        foreach (var key in known) row.TryAdd(key, last);
        return row;
    }

    /// <summary>A step that leaves boxes above its end comes in from above; one that leaves boxes at the same height or below comes in from below. A step may do both.</summary>
    private static IEnumerable<Way> Ways(StepArrow step, Dictionary<string, Part> boxes, List<Part> all)
    {
        var to = boxes[step.To];
        var from = step.From.Where(boxes.ContainsKey).Distinct(StringComparer.Ordinal).Select(f => boxes[f]).ToList();
        var down = from.Where(f => f.Row < to.Row).ToList();
        var back = from.Where(f => f.Row >= to.Row).ToList();
        if (down.Count > 0) yield return WayOf(step, down, to, to.Row - 1, all);
        if (back.Count > 0) yield return WayOf(step, back, to, to.Row + 1, all);
    }

    /// <summary>The label next to the end, and one place in every row between it and the farthest start; a start joins the line in the row next to it.</summary>
    private static Way WayOf(StepArrow step, List<Part> from, Part to, int row, List<Part> all)
    {
        var width = Math.Clamp(step.Label.Length * 7 + 24, 64, MaxLabelWidth);
        var label = new Part(step.Key, row, width);
        Join(label, to);
        var line = new Dictionary<int, Part> { [row] = label };
        var far = row < to.Row ? from.Min(f => f.Row) + 1 : Math.Max(row, from.Max(f => f.Row) - 1);
        var towards = far < row ? -1 : 1;
        for (var r = row; r != far; r += towards)
        {
            line[r + towards] = new Part(step.Key, r + towards, LineWidth);
            Join(line[r], line[r + towards]);
        }
        var joins = new List<(Part, Part)>();
        foreach (var f in from)
        {
            var at = line.GetValueOrDefault(row < to.Row ? f.Row + 1 : f.Row - 1, label);
            Join(f, at);
            joins.Add((f, at));
        }
        all.AddRange(line.Values);
        return new Way(step, label, joins, line.Values.Where(p => p != label).ToList(), to);
    }

    private static void Join(Part a, Part b)
    {
        var (up, down) = a.Row < b.Row ? (a, b) : (b, a);
        up.Below.Add(down);
        down.Above.Add(up);
    }

    /// <summary>Orders every row by the middle of the neighbours, down and up in turn.</summary>
    private static void Order(List<List<Part>> rows)
    {
        foreach (var row in rows) Number(row);
        for (var round = 0; round < Rounds; round++)
        {
            var down = round % 2 == 0;
            foreach (var row in down ? rows : Enumerable.Reverse(rows))
            {
                var wanted = row.ToDictionary(p => p, p => Middle(down ? p.Above : p.Below, p.X));
                var sorted = row.OrderBy(p => wanted[p]).ToList();
                row.Clear();
                row.AddRange(sorted);
                Number(row);
            }
        }
    }

    private static void Number(List<Part> row)
    {
        for (var i = 0; i < row.Count; i++) row[i].X = i - (row.Count - 1) / 2.0;
    }

    private static double Middle(IReadOnlyCollection<Part> near, double own) => near.Count == 0 ? own : near.Average(p => p.X);

    private static void Spread(List<List<Part>> rows)
    {
        foreach (var part in rows.SelectMany(r => r)) part.X *= BoxWidth + Gap;
        foreach (var row in rows) Nearest(row, row.Select(p => p.X).ToList());
        for (var round = 0; round < Rounds; round++)
            foreach (var row in round % 2 == 0 ? rows : Enumerable.Reverse(rows))
                Nearest(row, row.Select(p => Middle(p.Near.ToList(), p.X)).ToList());
    }

    /// <summary>Puts the parts of a row, in their order and without touching, as near to the wanted places as can be (least squares: neighbours that would touch move as one block).</summary>
    private static void Nearest(List<Part> row, List<double> wanted)
    {
        var offset = new double[row.Count];
        for (var i = 1; i < row.Count; i++) offset[i] = offset[i - 1] + (row[i - 1].Width + row[i].Width) / 2 + Gap;
        var blocks = new List<(double Sum, int Count)>();
        for (var i = 0; i < row.Count; i++)
        {
            blocks.Add((wanted[i] - offset[i], 1));
            while (blocks.Count > 1 && blocks[^2].Sum / blocks[^2].Count > blocks[^1].Sum / blocks[^1].Count)
            {
                var merged = (blocks[^2].Sum + blocks[^1].Sum, blocks[^2].Count + blocks[^1].Count);
                blocks.RemoveRange(blocks.Count - 2, 2);
                blocks.Add(merged);
            }
        }
        var at = 0;
        foreach (var (sum, count) in blocks)
            for (var k = 0; k < count; k++, at++) row[at].X = sum / count + offset[at];
    }

    private static Result Place(StepDiagramOptions options, List<List<Part>> rows, Dictionary<string, Part> boxes, List<Way> ways, bool rtl)
    {
        var left = rows.SelectMany(r => r).Min(p => p.X - p.Width / 2) - Margin;
        var width = rows.SelectMany(r => r).Max(p => p.X + p.Width / 2) + Margin - left;
        var middle = new Dictionary<int, double>();
        var y = Margin;
        foreach (var row in rows)
        {
            middle[row[0].Row] = y + HeightOf(row[0]) / 2;
            y += HeightOf(row[0]) + RowGap;
        }
        foreach (var part in rows.SelectMany(r => r)) part.X = rtl ? width - (part.X - left) : part.X - left;
        var lines = new Lines(middle, ways);
        return new Result(options.Boxes.DistinctBy(b => b.Key).Select(b => PlacedAt(boxes[b.Key], middle)).ToList(),
            ways.Select(w => new PlacedStep(w.Step, PlacedAt(w.Label, middle), w.Joins.Select(j => lines.Between(j.From, j.Joins)).Concat(lines.Through(w.Label, w.Passes)).ToList(),
                lines.Between(w.Label, w.To))).ToList(),
            width, y - RowGap + Margin);
    }

    private static double HeightOf(Part part) => part.Row % 2 == 0 ? BoxHeight : LabelHeight;

    private static PlacedPart PlacedAt(Part part, Dictionary<int, double> middle) => new(part.Key, part.X, middle[part.Row], part.Width, HeightOf(part));

    /// <summary>The lines between placed parts. The lines at one side of a box leave it side by side, in the order of where they lead, so each can be followed.</summary>
    private sealed class Lines
    {
        private readonly Dictionary<int, double> _middle;
        private readonly Dictionary<(Part Box, Part Other), double> _port = [];

        public Lines(Dictionary<int, double> middle, List<Way> ways)
        {
            _middle = middle;
            var ends = ways.SelectMany(w => w.Joins.Select(j => (Box: j.From, Other: j.Joins)).Append((Box: w.To, Other: w.Label))).Distinct().ToList();
            foreach (var side in ends.GroupBy(e => (e.Box, Down: e.Other.Row > e.Box.Row)))
            {
                var sorted = side.OrderBy(e => e.Other.X).ToList();
                var step = Math.Min(Port, (BoxWidth - 24) / sorted.Count);
                for (var i = 0; i < sorted.Count; i++) _port[sorted[i]] = sorted[i].Box.X + (i - (sorted.Count - 1) / 2.0) * step;
            }
        }

        /// <summary>A curve from the edge of one part to the facing edge of a part in the next row.</summary>
        public string Between(Part a, Part b)
        {
            var side = b.Row > a.Row ? 1 : -1;
            var (x1, y1) = (_port.GetValueOrDefault((a, b), a.X), _middle[a.Row] + side * HeightOf(a) / 2);
            var (x2, y2) = (_port.GetValueOrDefault((b, a), b.X), _middle[b.Row] - side * HeightOf(b) / 2);
            var half = LayeredDiagramLayout.N((y1 + y2) / 2);
            return $"M {LayeredDiagramLayout.N(x1)} {LayeredDiagramLayout.N(y1)} C {LayeredDiagramLayout.N(x1)} {half}, {LayeredDiagramLayout.N(x2)} {half}, {LayeredDiagramLayout.N(x2)} {LayeredDiagramLayout.N(y2)}";
        }

        /// <summary>The rest of a long line: straight through the rows it passes, and from each to the next one nearer to the label.</summary>
        public IEnumerable<string> Through(Part label, List<Part> passes)
        {
            foreach (var pass in passes)
            {
                var (x, y, half) = (LayeredDiagramLayout.N(pass.X), _middle[pass.Row], HeightOf(pass) / 2);
                yield return $"M {x} {LayeredDiagramLayout.N(y - half)} L {x} {LayeredDiagramLayout.N(y + half)}";
                var next = pass.Near.FirstOrDefault(p => p == label || passes.Contains(p) && Math.Abs(p.Row - label.Row) < Math.Abs(pass.Row - label.Row));
                if (next is not null) yield return Between(pass, next);
            }
        }
    }
}
