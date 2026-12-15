using System.Text.RegularExpressions;

namespace CheeseBoard.Formats;

/// <summary>Works out LTspice values: numbers, and <c>{expressions}</c> over the schematic's <c>.param</c> lines.</summary>
internal sealed partial class LtspiceExpressions
{
    private const int DeepestNesting = 50;

    private readonly Dictionary<string, string> _parameters = new(StringComparer.OrdinalIgnoreCase);

    public LtspiceExpressions(string directives)
    {
        foreach (Match line in ParameterLine().Matches(directives))
        {
            foreach (Match p in Assignment().Matches(line.Groups[1].Value)) _parameters[p.Groups[1].Value] = p.Groups[2].Value.Trim();
        }
        // A stepped parameter starts with its first value.
        foreach (Match m in StepLine().Matches(directives)) _parameters.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
    }

    public bool TryEvaluate(string text, out double value)
    {
        value = 0;
        text = text.Trim();
        if (text.Length == 0) return false;
        if (LtspiceParts.TryNumber(text, out value)) return true;
        if (text.StartsWith("R=", StringComparison.OrdinalIgnoreCase)) text = text[2..].Trim();
        if (text[0] == '{' && text.IndexOf('}', StringComparison.Ordinal) is > 0 and var end) text = text[1..end];
        return Evaluate(text, 0, out value);
    }

    private bool Evaluate(string text, int depth, out double value)
    {
        var parser = new Parser(this, text.Trim().Trim('{', '}'), depth);
        return parser.TryAll(out value) && double.IsFinite(value);
    }

    private sealed class Parser(LtspiceExpressions owner, string text, int depth)
    {
        private int _at;
        private int _nested = depth;
        private bool _failed;

        public bool TryAll(out double value)
        {
            value = Sum();
            Skip();
            return !_failed && _at == text.Length;
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) ++_at;
        }

        private bool Take(char c)
        {
            Skip();
            if (_at >= text.Length || text[_at] != c) return false;
            ++_at;
            return true;
        }

        private double Sum()
        {
            var v = Product();
            while (!_failed)
            {
                if (Take('+')) v += Product();
                else if (Take('-')) v -= Product();
                else break;
            }
            return v;
        }

        private double Product()
        {
            var v = Power();
            while (!_failed)
            {
                if (_at + 1 < text.Length && text[_at] == '*' && text[_at + 1] == '*') break;
                if (Take('*')) v *= Power();
                else if (Take('/')) v /= Power();
                else break;
            }
            return v;
        }

        private double Power()
        {
            var v = Single();
            Skip();
            if (_at + 1 < text.Length && text[_at] == '*' && text[_at + 1] == '*')
            {
                _at += 2;
                return Math.Pow(v, Power());
            }
            return v;
        }

        private double Fail()
        {
            _failed = true;
            return 0;
        }

        private double Single()
        {
            if (++_nested > DeepestNesting) return Fail();
            try
            {
                if (Take('-')) return -Single();
                if (Take('+')) return Single();
                if (Take('('))
                {
                    var inner = Sum();
                    return Take(')') ? inner : Fail();
                }
                Skip();
                var start = _at;
                if (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
                {
                    while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '.' || (text[_at] is '+' or '-' && char.ToLowerInvariant(text[_at - 1]) == 'e' && _at - 1 > start && char.IsAsciiDigit(text[_at - 2])))) ++_at;
                    return LtspiceParts.TryNumber(text[start.._at], out var n) ? n : Fail();
                }
                while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '_')) ++_at;
                var name = text[start.._at];
                if (name.Length == 0) return Fail();
                if (Take('('))
                {
                    var x = Sum();
                    double? y = Take(',') ? Sum() : null;
                    if (!Take(')')) return Fail();
                    return (name.ToLowerInvariant(), y) switch
                    {
                        ("sqrt", null) => Math.Sqrt(x),
                        ("exp", null) => Math.Exp(x),
                        ("ln" or "log", null) => Math.Log(x),
                        ("log10", null) => Math.Log10(x),
                        ("abs", null) => Math.Abs(x),
                        ("pow" or "pwr", { } p) => Math.Pow(x, p),
                        ("min", { } p) => Math.Min(x, p),
                        ("max", { } p) => Math.Max(x, p),
                        // A Monte Carlo value is its middle.
                        ("mc" or "gauss" or "flat", _) => name.Equals("mc", StringComparison.OrdinalIgnoreCase) ? x : 0,
                        _ => Fail(),
                    };
                }
                if (owner._parameters.TryGetValue(name, out var definition)) return owner.Evaluate(definition, _nested, out var v) ? v : Fail();
                return name.Equals("pi", StringComparison.OrdinalIgnoreCase) ? Math.PI : Fail();
            }
            finally
            {
                --_nested;
            }
        }
    }

    [GeneratedRegex(@"^\s*\.param\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ParameterLine();

    [GeneratedRegex(@"(\w+)\s*=?\s*(\{[^}]*\}|(?:(?!\s+\w+\s*=)[^;])+)")]
    private static partial Regex Assignment();

    [GeneratedRegex(@"^\s*\.step\s+(?:(?:dec|oct|lin)\s+)?param\s+(\w+)\s+(?:list\s+)?(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex StepLine();
}
