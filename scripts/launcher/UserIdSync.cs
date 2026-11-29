// Points the top-level "userID" of .claude.json at the cac env's user_id.
// Only the value's bytes change; every other byte of the file is kept as it was (no reformat).
using System;
using System.IO;
using System.Text;

static class UserIdSync
{
    const string Key = "userID";

    public static void Apply(string path, string userId)
    {
        if (!File.Exists(path)) return;
        byte[] raw = File.ReadAllBytes(path);
        int skip = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        // Throwing decoder: a file that is not clean UTF-8 is left alone rather than re-encoded.
        Encoding utf8 = new UTF8Encoding(false, true);
        string text = utf8.GetString(raw, skip, raw.Length - skip);

        int valueStart, valueEnd, rootOpen;
        bool found = FindTopLevel(text, out valueStart, out valueEnd, out rootOpen);
        if (rootOpen < 0) return;

        string want = "\"" + userId + "\"";
        string next;
        if (found)
        {
            if (text.Substring(valueStart, valueEnd - valueStart) == want) return;
            next = text.Substring(0, valueStart) + want + text.Substring(valueEnd);
        }
        else
        {
            int after = SkipWs(text, rootOpen + 1);
            bool empty = after < text.Length && text[after] == '}';
            next = text.Substring(0, rootOpen + 1) + "\n  \"" + Key + "\": " + want + (empty ? "" : ",")
                 + text.Substring(rootOpen + 1);
        }

        byte[] body = utf8.GetBytes(next);
        byte[] output = new byte[skip + body.Length];
        Array.Copy(raw, output, skip);
        Array.Copy(body, 0, output, skip, body.Length);
        File.WriteAllBytes(path, output);
    }

    // Walks the JSON once. Returns the [start, end) span of the root object's "userID" value and
    // the index of the root '{' (-1 when the root is not an object). Nested "userID" keys are ignored.
    static bool FindTopLevel(string t, out int valueStart, out int valueEnd, out int rootOpen)
    {
        valueStart = valueEnd = rootOpen = -1;
        int i = SkipWs(t, 0);
        if (i >= t.Length || t[i] != '{') return false;
        rootOpen = i;
        int depth = 0;
        while (i < t.Length)
        {
            char c = t[i];
            if (c == '"')
            {
                int end = StringEnd(t, i);
                int colon = SkipWs(t, end);
                if (depth == 1 && colon < t.Length && t[colon] == ':')
                {
                    if (t.Substring(i + 1, end - i - 2) == Key)
                    {
                        valueStart = SkipWs(t, colon + 1);
                        valueEnd = t[valueStart] == '"' ? StringEnd(t, valueStart) : TokenEnd(t, valueStart);
                        return true;
                    }
                    i = colon + 1;
                    continue;
                }
                i = end;
                continue;
            }
            if (c == '{' || c == '[') depth++;
            else if (c == '}' || c == ']') depth--;
            i++;
        }
        return false;
    }

    // Index just past the closing quote of the string that opens at i.
    static int StringEnd(string t, int i)
    {
        for (int j = i + 1; j < t.Length; j++)
        {
            if (t[j] == '\\') j++;
            else if (t[j] == '"') return j + 1;
        }
        throw new FormatException("unterminated string in .claude.json");
    }

    // End of a bare literal: null, true, false or a number.
    static int TokenEnd(string t, int i)
    {
        while (i < t.Length && t[i] != ',' && t[i] != '}' && !char.IsWhiteSpace(t[i])) i++;
        return i;
    }

    static int SkipWs(string t, int i)
    {
        while (i < t.Length && char.IsWhiteSpace(t[i])) i++;
        return i;
    }
}
