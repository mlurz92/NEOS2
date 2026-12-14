using System.Text;

namespace NEOS.Core.Query;

/// <summary>
/// Parser für die Stichwortsuche. Syntax:
///   Begriff1 Begriff2         → UND (implizit)
///   A UND B / A AND B / A &amp; B
///   A ODER B / A OR B / A | B
///   NICHT A / NOT A / -A      → Ausschluss
///   "Wortfolge"               → Phrase
///   ( … )                     → Gruppierung
/// Groß-/Kleinschreibung wird ignoriert; Begriffe werden als Wortbestandteil gesucht (optional als ganzes Wort).
/// </summary>
public static class KeywordParser
{
    public abstract record Node;
    public sealed record Term(string Text) : Node;
    public sealed record And(Node Left, Node Right) : Node;
    public sealed record Or(Node Left, Node Right) : Node;
    public sealed record Not(Node Inner) : Node;

    private enum T { Word, Phrase, And, Or, Not, LParen, RParen }
    private readonly record struct Tok(T Type, string Text);

    public static Node? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var toks = Lex(input);
        int pos = 0;
        var n = ParseOr(toks, ref pos);
        return n;
    }

    private static List<Tok> Lex(string s)
    {
        var r = new List<Tok>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (c == '(') { r.Add(new Tok(T.LParen, "(")); i++; continue; }
            if (c == ')') { r.Add(new Tok(T.RParen, ")")); i++; continue; }
            if (c == '&') { r.Add(new Tok(T.And, "&")); i++; continue; }
            if (c == '|') { r.Add(new Tok(T.Or, "|")); i++; continue; }
            if (c == '"' || c == '„' || c == '“')
            {
                int j = i + 1; var sb = new StringBuilder();
                while (j < s.Length && s[j] != '"' && s[j] != '“' && s[j] != '”') sb.Append(s[j++]);
                if (sb.Length > 0) r.Add(new Tok(T.Phrase, sb.ToString()));
                i = j + 1; continue;
            }
            if (c == '-' && (r.Count == 0 || r[^1].Type != T.Word || (i > 0 && char.IsWhiteSpace(s[i - 1]))) && i + 1 < s.Length && !char.IsWhiteSpace(s[i + 1]))
            {
                r.Add(new Tok(T.Not, "-")); i++; continue;
            }
            int k = i; var w = new StringBuilder();
            while (k < s.Length && !char.IsWhiteSpace(s[k]) && s[k] != '(' && s[k] != ')' && s[k] != '"' && s[k] != ',') w.Append(s[k++]);
            i = k;
            var word = w.ToString();
            switch (word.ToUpperInvariant())
            {
                case "UND": case "AND": r.Add(new Tok(T.And, word)); break;
                case "ODER": case "OR": r.Add(new Tok(T.Or, word)); break;
                case "NICHT": case "NOT": r.Add(new Tok(T.Not, word)); break;
                default: r.Add(new Tok(T.Word, word)); break;
            }
        }
        return r;
    }

    private static Node? ParseOr(List<Tok> t, ref int p)
    {
        var left = ParseAnd(t, ref p);
        while (p < t.Count && t[p].Type == T.Or)
        {
            p++;
            var right = ParseAnd(t, ref p);
            if (left is null) left = right;
            else if (right is not null) left = new Or(left, right);
        }
        return left;
    }

    private static Node? ParseAnd(List<Tok> t, ref int p)
    {
        var left = ParseUnary(t, ref p);
        while (p < t.Count && t[p].Type is T.And or T.Word or T.Phrase or T.Not or T.LParen)
        {
            if (t[p].Type == T.And) p++;
            var right = ParseUnary(t, ref p);
            if (left is null) left = right;
            else if (right is not null) left = new And(left, right);
        }
        return left;
    }

    private static Node? ParseUnary(List<Tok> t, ref int p)
    {
        if (p >= t.Count) return null;
        if (t[p].Type == T.Not)
        {
            p++;
            var inner = ParseUnary(t, ref p);
            return inner is null ? null : new Not(inner);
        }
        if (t[p].Type == T.LParen)
        {
            p++;
            var inner = ParseOr(t, ref p);
            if (p < t.Count && t[p].Type == T.RParen) p++;
            return inner;
        }
        if (t[p].Type is T.Word or T.Phrase) return new Term(t[p++].Text);
        p++; // überzählige Operatoren/Klammern ignorieren
        return null;
    }

    public static string Describe(Node? n) => n switch
    {
        null => "",
        Term x => x.Text.Contains(' ') ? $"\"{x.Text}\"" : x.Text,
        And x => $"({Describe(x.Left)} UND {Describe(x.Right)})",
        Or x => $"({Describe(x.Left)} ODER {Describe(x.Right)})",
        Not x => $"NICHT {Describe(x.Inner)}",
        _ => ""
    };
}
