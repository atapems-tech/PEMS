using System.Globalization;
using Lx = System.Linq.Expressions;

namespace PEMS.Application.Expressions;

public static partial class ExpressionCompiler
{
    // SCRUM-1177 (B9): the database form of an expression, for a filter over a table ("OnHandQuantity - ReservedQuantity <= ReorderPoint"). It gives what Eval gives, part for part:
    // numbers are double? (a whole-number or decimal field is read as one, as ExpressionValues.Normalize reads it), null runs through + - * / and a minus, == and != are null-safe and
    // strict about kinds, an ordering with a null side is false, and null counts as false in and/or/not. Only the parts the database answers the same way are translated: literals,
    // fields, + - * /, a minus, == != < <= > >=, and/or/not, coalesce, abs, min and max. Anything else is "not-translatable": a list, an index, ?: and if, in, %, a division by anything
    // but a number other than zero, an ordering of texts (a database orders by its collation), a field that is not a number, a text, a yes/no or a date, the other functions, and a mix of
    // kinds whose answer would depend on a null (Eval would give a value for null and a "type" error otherwise).
    // SCRUM-1177 (B9, for B8's inspection priority): dates. A date field is its day (Eval reads a DateTime as "yyyy-MM-dd" text, so the time of day never counts), today() is the day of the
    // clock given to ToLinq (a constant of the query, the "now" Eval would be given), and addDays(date, n) adds a whole number of days. Dates compare (== != < <= > >=) with dates, and with a
    // text literal that is exactly a day ("2026-11-16"): Eval compares those as ISO texts, which orders them as days. Any other mix with a date stays not-translatable.
    internal static class Linq
    {
        private enum Kind { Null, Number, Text, YesNo, Date }

        private readonly record struct Part(Lx.Expression E, Kind Kind);

        private static readonly Part Nothing = new(Lx.Expression.Constant(null, typeof(object)), Kind.Null);

        public static Lx.Expression Translate(Node root, Func<string, Lx.Expression?> property, DateTime today) => Of(root, property, today.Date).E;

        private static ExpressionException No(string what) => new("not-translatable", $"{what} cannot be part of a database filter.");

        private static Part Of(Node n, Func<string, Lx.Expression?> property, DateTime today) => n switch
        {
            Literal { Value: null } => Nothing,
            Literal { Value: double d } => new(Lx.Expression.Constant(d, typeof(double?)), Kind.Number),
            Literal { Value: string s } => new(Lx.Expression.Constant(s, typeof(string)), Kind.Text),
            Literal { Value: bool b } => new(Lx.Expression.Constant(b, typeof(bool?)), Kind.YesNo),
            Ident or Member => Field(n, property),
            Unary u => OfUnary(u.Op, Of(u.Operand, property, today)),
            Binary b => OfBinary(b.Op, Of(b.Left, property, today), Of(b.Right, property, today)),
            Call c => OfCall(c.Name, c.Args.Select(a => Of(a, property, today)).ToList(), today),
            Index => throw No("An index ([...])"),
            ArrayLit => throw No("A list"),
            Ternary => throw No("A choice (?:)"),
            _ => throw No("This part"),
        };

        // a name (or a dotted name) is the field the caller gives for it, read as a number (double?), a text or a yes/no (bool?)
        private static Part Field(Node n, Func<string, Lx.Expression?> property)
        {
            var path = Path(n) ?? throw No("A field of an index or a call");
            var e = property(path) ?? throw No($"\"{path}\"");
            var type = Nullable.GetUnderlyingType(e.Type) ?? e.Type;
            if (type == typeof(string)) return new(e, Kind.Text);
            if (type == typeof(bool)) return new(e.Type == typeof(bool?) ? e : Lx.Expression.Convert(e, typeof(bool?)), Kind.YesNo);
            if (type == typeof(double)) return new(e.Type == typeof(double?) ? e : Lx.Expression.Convert(e, typeof(double?)), Kind.Number);
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) || type == typeof(float) || type == typeof(decimal))
                return new(Lx.Expression.Convert(e.Type == type ? Lx.Expression.Convert(e, typeof(double)) : e, typeof(double?)), Kind.Number);
            if (type == typeof(DateTime))   // SCRUM-1177: its day, as Eval reads it ("yyyy-MM-dd")
                return new(e.Type == type
                    ? Lx.Expression.Convert(Lx.Expression.Property(e, nameof(DateTime.Date)), typeof(DateTime?))
                    // HasValue, not "== null": EF Core removes a null check written as "x == null ? null : x...", and the day of an empty date then throws where the query runs in memory
                    : Lx.Expression.Condition(Lx.Expression.Property(e, nameof(Nullable<DateTime>.HasValue)),
                        Lx.Expression.Convert(Lx.Expression.Property(Lx.Expression.Property(e, nameof(Nullable<DateTime>.Value)), nameof(DateTime.Date)), typeof(DateTime?)), Lx.Expression.Constant(null, typeof(DateTime?))), Kind.Date);
            throw No($"\"{path}\" ({type.Name})");
        }

        private static string? Path(Node n) => n switch
        {
            Ident i => i.Name,
            Member m when Path(m.Target) is { } target => target + "." + m.Name,
            _ => null,
        };

        private static Part OfUnary(string op, Part a) => (op, a.Kind) switch
        {
            ("neg", Kind.Null) => Nothing,
            ("neg", Kind.Number) when a.E is Lx.ConstantExpression { Value: double d } => new(Lx.Expression.Constant(-d, typeof(double?)), Kind.Number),
            ("neg", Kind.Number) => new(Lx.Expression.Negate(a.E), Kind.Number),
            ("not", Kind.Null or Kind.YesNo) => YesNo(Lx.Expression.Not(Truth(a))),
            _ => throw No(op == "not" ? "\"not\" of a number or a text" : "A minus of a text or a yes/no"),
        };

        private static Part OfBinary(string op, Part l, Part r)
        {
            switch (op)
            {
                case "and" or "or":
                    if (l.Kind is Kind.Number or Kind.Text or Kind.Date || r.Kind is Kind.Number or Kind.Text or Kind.Date) throw No($"\"{op}\" of a number, a text or a date");
                    return YesNo(op == "and" ? Lx.Expression.AndAlso(Truth(l), Truth(r)) : Lx.Expression.OrElse(Truth(l), Truth(r)));
                case "==" or "!=":
                    (l, r) = DayLiterals(l, r);
                    if ((l.Kind == Kind.Date && r.Kind == Kind.Text) || (r.Kind == Kind.Date && l.Kind == Kind.Text)) throw No($"\"{op}\" of a date and a text other than a day (\"yyyy-MM-dd\")");
                    return YesNo(op == "==" ? Same(l, r) : Lx.Expression.Not(Same(l, r)));
                case "<" or "<=" or ">" or ">=":
                    if (l.Kind == Kind.Null || r.Kind == Kind.Null) return YesNo(Lx.Expression.Constant(false));
                    (l, r) = DayLiterals(l, r);
                    if (!(l.Kind == r.Kind && l.Kind is Kind.Number or Kind.Date)) throw No("An ordering of anything but two numbers or two dates");
                    var order = op switch
                    {
                        "<" => Lx.Expression.LessThan(l.E, r.E),
                        "<=" => Lx.Expression.LessThanOrEqual(l.E, r.E),
                        ">" => Lx.Expression.GreaterThan(l.E, r.E),
                        _ => Lx.Expression.GreaterThanOrEqual(l.E, r.E),
                    };
                    // false when a side is null, written out so that a "not" around it keeps that answer in the database too
                    return YesNo(Lx.Expression.AndAlso(HasValue(l), Lx.Expression.AndAlso(HasValue(r), order)));
                case "+" or "-" or "*" or "/":
                    if (l.Kind == Kind.Null || r.Kind == Kind.Null) return Nothing;
                    if (op == "+" && l.Kind == Kind.Text && r.Kind == Kind.Text)
                        return new(Lx.Expression.Condition(Lx.Expression.OrElse(IsNull(l), IsNull(r)), Lx.Expression.Constant(null, typeof(string)),
                            Lx.Expression.Call(typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!, l.E, r.E)), Kind.Text);
                    if (l.Kind != Kind.Number || r.Kind != Kind.Number) throw No($"\"{op}\" of anything but two numbers (or two texts for +)");
                    if (op == "/" && !(r.E is Lx.ConstantExpression { Value: double divisor } && divisor != 0)) throw No("A division by anything but a number other than zero");
                    return new(op switch
                    {
                        "+" => Lx.Expression.Add(l.E, r.E),
                        "-" => Lx.Expression.Subtract(l.E, r.E),
                        "*" => Lx.Expression.Multiply(l.E, r.E),
                        _ => Lx.Expression.Divide(l.E, r.E),
                    }, Kind.Number);
                default: throw No($"\"{op}\"");   // in, %
            }
        }

        private static Part OfCall(string name, List<Part> args, DateTime today)
        {
            var given = args.Where(a => a.Kind != Kind.Null).ToList();   // a null literal is never the answer of coalesce, min or max
            switch (name)
            {
                case "coalesce":
                    if (given.Count == 0) return Nothing;
                    if (given.Any(a => a.Kind != given[0].Kind)) throw No("coalesce of values of different kinds");
                    return new(given.Take(given.Count - 1).Reverse().Aggregate(given[^1].E, (rest, a) => Lx.Expression.Coalesce(a.E, rest)), given[0].Kind);
                case "abs":
                    if (args[0].Kind == Kind.Null) return Nothing;
                    if (args[0].Kind != Kind.Number) throw No("abs of anything but a number");
                    return new(Lx.Expression.Condition(IsNull(args[0]), Lx.Expression.Constant(null, typeof(double?)),
                        Lx.Expression.Convert(Lx.Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!, Lx.Expression.Property(args[0].E, nameof(Nullable<double>.Value))), typeof(double?))), Kind.Number);
                case "min" or "max":
                    if (given.Count == 0) return Nothing;
                    if (given.Any(a => a.Kind != Kind.Number)) throw No($"{name} of anything but numbers");
                    if (given.Count > 4) throw No($"{name} of more than 4 values");   // each value is repeated in the comparisons that follow it
                    return new(given.Skip(1).Aggregate(given[0].E, (best, a) => Pick(best, a.E, name == "min")), Kind.Number);
                case "today": return Day(today);   // SCRUM-1177: the clock of the query, as Eval's ctx.Now
                case "addDays":
                    // Eval: a date (the first 10 characters of a text) plus n days, null when the first is no date or n no number; here only a whole number of days (a database adds whole days)
                    var start = args[0].Kind == Kind.Text && args[0].E is Lx.ConstantExpression { Value: string st } ? (TryDay(st, prefix: true, out var sd) ? Day(sd) : Nothing) : args[0];
                    if (start.Kind == Kind.Null || args[1].Kind == Kind.Null) return Nothing;
                    if (start.Kind != Kind.Date) throw No("addDays of anything but a date");
                    if (args[1].E is not Lx.ConstantExpression { Value: double n } || n != Math.Floor(n) || Math.Abs(n) > 100000) throw No("addDays of anything but a whole number of days");
                    if (start.E is Lx.ConstantExpression { Value: DateTime cd }) return Day(cd.AddDays(n));
                    return new(Lx.Expression.Condition(IsNull(start), Lx.Expression.Constant(null, typeof(DateTime?)),
                        Lx.Expression.Convert(Lx.Expression.Call(Lx.Expression.Property(start.E, nameof(Nullable<DateTime>.Value)), typeof(DateTime).GetMethod(nameof(DateTime.AddDays), [typeof(double)])!,
                            Lx.Expression.Constant(n)), typeof(DateTime?))), Kind.Date);
                default: throw No($"The function {name}");
            }
        }

        // SCRUM-1177: a day as a constant of the query
        private static Part Day(DateTime d) => new(Lx.Expression.Constant(d.Date, typeof(DateTime?)), Kind.Date);

        // Eval's TryDate: "yyyy-MM-dd", for addDays the first 10 characters of a longer text; a comparison takes a literal that is exactly a day
        private static bool TryDay(string s, bool prefix, out DateTime d)
        {
            d = default;
            if (s.Length < 10 || (!prefix && s.Length != 10)) return false;
            return DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        // SCRUM-1177: next to a date, a text literal that is exactly a day is that day (Eval compares both as ISO texts, which order and match as days)
        private static (Part, Part) DayLiterals(Part l, Part r)
        {
            static Part AsDay(Part p) => p.Kind == Kind.Text && p.E is Lx.ConstantExpression { Value: string s } && TryDay(s, prefix: false, out var d) ? Day(d) : p;
            if (l.Kind == Kind.Date) r = AsDay(r);
            if (r.Kind == Kind.Date) l = AsDay(l);
            return (l, r);
        }

        // the smaller (or larger) of two numbers; a null one is passed over, as Eval passes over nulls
        private static Lx.Expression Pick(Lx.Expression a, Lx.Expression b, bool min)
        {
            var none = Lx.Expression.Constant(null, typeof(double?));
            return Lx.Expression.Condition(Lx.Expression.Equal(a, none), b,
                Lx.Expression.Condition(Lx.Expression.Equal(b, none), a,
                    Lx.Expression.Condition(min ? Lx.Expression.LessThanOrEqual(a, b) : Lx.Expression.GreaterThanOrEqual(a, b), a, b)));
        }

        // == as Eval.Equal: null equals null only, and values of two kinds are never equal (so only when both are null)
        private static Lx.Expression Same(Part l, Part r)
        {
            if (l.Kind == Kind.Null && r.Kind == Kind.Null) return Lx.Expression.Constant(true);
            if (l.Kind == Kind.Null) return IsNull(r);
            if (r.Kind == Kind.Null) return IsNull(l);
            if (l.Kind != r.Kind) return Lx.Expression.AndAlso(IsNull(l), IsNull(r));
            return Lx.Expression.Equal(l.E, r.E);
        }

        // a condition as Eval.Truth reads it: true is true, null and false are false
        private static Lx.Expression Truth(Part a) => a.Kind == Kind.Null ? Lx.Expression.Constant(false) : Lx.Expression.Equal(a.E, Lx.Expression.Constant(true, typeof(bool?)));

        private static Part YesNo(Lx.Expression test) => new(Lx.Expression.Convert(test, typeof(bool?)), Kind.YesNo);

        private static Lx.Expression IsNull(Part a) => Lx.Expression.Equal(a.E, Lx.Expression.Constant(null, a.E.Type));

        private static Lx.Expression HasValue(Part a) => Lx.Expression.NotEqual(a.E, Lx.Expression.Constant(null, a.E.Type));
    }
}
