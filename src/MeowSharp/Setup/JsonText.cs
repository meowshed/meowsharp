// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;

namespace MeowSharp.Setup;

/// <summary>Edits JSON as text, so that the comments and the layout of its owner stay.</summary>
internal static class JsonText
{
    /// <summary>The text without one property, or the same text when it isn't there.</summary>
    /// <param name="text">JSON, also with comments and commas at the end.</param>
    /// <param name="path">The names from the outermost object to the property.</param>
    public static string Remove(string text, IReadOnlyList<string> path)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (Find(bytes, path) is not var (start, end))
        {
            return text;
        }

        var comma = Next(bytes, end);
        if (comma < bytes.Length && bytes[comma] == ',')
        {
            end = comma + 1;
        }

        // The rest of the line before it, when it is alone there.
        var line = start;
        while (line > 0 && bytes[line - 1] is (byte)' ' or (byte)'\t')
        {
            line--;
        }

        if (line > 0 && bytes[line - 1] == '\n')
        {
            start = line - 1;
            start -= start > 0 && bytes[start - 1] == '\r' ? 1 : 0;
        }

        // Without a property after it, the comma before it separates nothing.
        if (Next(bytes, end) is var next && next < bytes.Length && bytes[next] == '}')
        {
            var before = start;
            while (before > 0 && char.IsWhiteSpace((char)bytes[before - 1]))
            {
                before--;
            }

            if (before > 0 && bytes[before - 1] == ',')
            {
                start = before - 1;
            }
        }

        return Encoding.UTF8.GetString(bytes.AsSpan(0, start)) + Encoding.UTF8.GetString(bytes.AsSpan(end));
    }

    private static (int Start, int End)? Find(byte[] bytes, IReadOnlyList<string> path)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        reader.Read();
        for (var level = 0; reader.Read() && reader.TokenType == JsonTokenType.PropertyName;)
        {
            if (!reader.ValueTextEquals(path[level]))
            {
                reader.Skip();
                continue;
            }

            var start = (int)reader.TokenStartIndex;
            reader.Read();
            if (++level == path.Count)
            {
                reader.Skip();
                return (start, (int)reader.BytesConsumed);
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The next place that isn't white space or a comment.</summary>
    private static int Next(byte[] bytes, int at)
    {
        while (at < bytes.Length)
        {
            if (char.IsWhiteSpace((char)bytes[at]))
            {
                at++;
            }
            else if (bytes.AsSpan(at).StartsWith("//"u8))
            {
                at = Array.IndexOf(bytes, (byte)'\n', at) is >= 0 and var end ? end : bytes.Length;
            }
            else if (bytes.AsSpan(at).StartsWith("/*"u8))
            {
                at += bytes.AsSpan(at).IndexOf("*/"u8) + 2;
            }
            else
            {
                break;
            }
        }

        return at;
    }
}
