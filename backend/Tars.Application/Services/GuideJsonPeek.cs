using System.Text;

namespace Tars.Application.Services;

public static class GuideJsonPeek
{
    public sealed record Result(string? Intent, bool? InScope, string Answer, IReadOnlyList<string> Steps);

    public static Result Read(string partial)
    {
        string? intent = null; bool? inScope = null; var answer = ""; var steps = new List<string>();
        var s = partial ?? "";
        var i = s.IndexOf('{');
        if (i < 0) return new(null, null, "", steps);
        i++;
        while (true)
        {
            SkipSeparators(s, ref i);
            if (i >= s.Length || s[i] == '}') break;
            if (s[i] != '"') break;
            var (key, keyDone) = ReadString(s, ref i);
            if (!keyDone) break;
            SkipWhite(s, ref i);
            if (i >= s.Length || s[i] != ':') break;
            i++;
            SkipWhite(s, ref i);
            if (i >= s.Length) break;

            var c = s[i];
            if (c == '"')
            {
                var (value, done) = ReadString(s, ref i);
                if (key == "answer") answer = value;
                else if (key == "intent" && done) intent = value.Trim().ToLowerInvariant();
                if (!done) break;
            }
            else if (c == '[')
            {
                i++;
                var arrayDone = false;
                while (true)
                {
                    SkipSeparators(s, ref i);
                    if (i >= s.Length) break;
                    if (s[i] == ']') { i++; arrayDone = true; break; }
                    if (s[i] == '"')
                    {
                        var (item, done) = ReadString(s, ref i);
                        if (!done) break;
                        if (key == "steps" && item.Trim().Length > 0) steps.Add(item.Trim());
                    }
                    else if (!SkipScalar(s, ref i)) break;
                }
                if (!arrayDone) break;
            }
            else
            {
                var start = i;
                if (!SkipScalar(s, ref i)) break;
                var literal = s[start..i];
                if (key == "inScope") inScope = literal == "true" ? true : literal == "false" ? false : null;
            }
        }
        return new(intent, inScope, answer, steps);
    }

    private static void SkipWhite(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    private static void SkipSeparators(string s, ref int i) { while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++; }

    private static bool SkipScalar(string s, ref int i)
    {
        if (s[i] == '{')
        {
            var depth = 0;
            while (i < s.Length)
            {
                if (s[i] == '"') { if (!ReadString(s, ref i).Done) return false; continue; }
                if (s[i] == '{') depth++;
                else if (s[i] == '}' && --depth == 0) { i++; return true; }
                i++;
            }
            return false;
        }
        var start = i;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '-' or '+' or '.')) i++;
        return i > start && i < s.Length;
    }

    private static (string Value, bool Done) ReadString(string s, ref int i)
    {
        var sb = new StringBuilder();
        i++;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '"') { i++; return (sb.ToString(), true); }
            if (c != '\\') { sb.Append(c); i++; continue; }
            if (i + 1 >= s.Length) break;
            var e = s[i + 1];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'u':
                    if (i + 6 > s.Length) { i = s.Length; return (sb.ToString(), false); }
                    if (int.TryParse(s.AsSpan(i + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out var code)) sb.Append((char)code);
                    i += 6;
                    continue;
                default: sb.Append(e); break;
            }
            i += 2;
        }
        i = s.Length;
        return (sb.ToString(), false);
    }
}
