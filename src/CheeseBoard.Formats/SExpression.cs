using System.Text;

namespace CheeseBoard.Formats;

/// <summary>A node of an s-expression (KiCad's file syntax): an atom or a list. Ported from PerfCad.</summary>
public abstract record SExpr
{
    /// <summary>Parses one s-expression (trailing whitespace allowed).</summary>
    /// <exception cref="FormatException">The text is malformed.</exception>
    public static SExpr Parse(string text)
    {
        var parser = new SExprParser(text);
        var result = parser.ParseExpr();
        parser.SkipWhitespace();
        if (!parser.AtEnd) throw parser.Error("unexpected content after the end of the expression");
        return result;
    }

    /// <summary>A string as a quoted s-expression atom.</summary>
    public static string Quote(string s) =>
        "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}

/// <summary>An atom; <see cref="Quoted"/> tells whether it was written as a string.</summary>
public sealed record SAtom(string Value, bool Quoted) : SExpr
{
    public override string ToString() => Quoted ? Quote(Value) : Value;
}

/// <summary>A list; in KiCad files the first item names the node, like <c>(ref "R1")</c>.</summary>
public sealed record SList(IReadOnlyList<SExpr> Items) : SExpr
{
    /// <summary>The head symbol, or null if the list is empty or starts with a list.</summary>
    public string? Head => Items.Count > 0 && Items[0] is SAtom a ? a.Value : null;

    /// <summary>The child lists with this head.</summary>
    public IEnumerable<SList> Children(string head) =>
        Items.OfType<SList>().Where(l => string.Equals(l.Head, head, StringComparison.OrdinalIgnoreCase));

    /// <summary>The first child list with this head, or null.</summary>
    public SList? Child(string head) => Children(head).FirstOrDefault();

    /// <summary>The first argument of the child with this head: "R1" for <c>(ref "R1")</c>.</summary>
    public string? Value(string head) => Child(head) is { Items.Count: >= 2 } c && c.Items[1] is SAtom a ? a.Value : null;
}

internal sealed class SExprParser(string text)
{
    private int _pos;
    private int _line = 1;
    private int _column = 1;

    public bool AtEnd => _pos >= text.Length;

    public FormatException Error(string message) => new($"{message} at line {_line}, column {_column}");

    public void SkipWhitespace()
    {
        while (!AtEnd)
        {
            var c = text[_pos];
            if (char.IsWhiteSpace(c))
            {
                Advance();
            }
            else if (c == '#' && (_pos == 0 || text[_pos - 1] == '\n'))
            {
                while (!AtEnd && text[_pos] != '\n') Advance();
            }
            else
            {
                break;
            }
        }
    }

    public SExpr ParseExpr()
    {
        SkipWhitespace();
        if (AtEnd) throw Error("unexpected end of input");
        var c = text[_pos];
        if (c == '(')
        {
            Advance();
            var items = new List<SExpr>();
            while (true)
            {
                SkipWhitespace();
                if (AtEnd) throw Error("missing ')'");
                if (text[_pos] == ')')
                {
                    Advance();
                    return new SList(items);
                }
                items.Add(ParseExpr());
            }
        }
        if (c == ')') throw Error("unexpected ')'");
        if (c == '"') return ParseString();
        var start = _pos;
        while (!AtEnd && !char.IsWhiteSpace(text[_pos]) && text[_pos] is not '(' and not ')' and not '"') Advance();
        return new SAtom(text[start.._pos], false);
    }

    private SAtom ParseString()
    {
        Advance();
        var sb = new StringBuilder();
        while (true)
        {
            if (AtEnd) throw Error("unterminated string");
            var c = text[_pos];
            Advance();
            if (c == '"') return new SAtom(sb.ToString(), true);
            if (c == '\\' && !AtEnd)
            {
                var e = text[_pos];
                Advance();
                sb.Append(e switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    _ => e,
                });
            }
            else
            {
                sb.Append(c);
            }
        }
    }

    private void Advance()
    {
        if (text[_pos] == '\n')
        {
            ++_line;
            _column = 1;
        }
        else
        {
            ++_column;
        }
        ++_pos;
    }
}
