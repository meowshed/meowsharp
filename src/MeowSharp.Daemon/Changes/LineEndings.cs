// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Changes;

/// <summary>Changes line breaks and nothing else.</summary>
/// <remarks>
/// .NET's own method also takes form feeds and Unicode's separators for line breaks. In a literal, these are content.
/// </remarks>
internal static class LineEndings
{
    /// <summary>The text with one kind of line break.</summary>
    public static string WithLineEndings(this string text, string ending = "\n")
    {
        var plain = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return ending == "\n" ? plain : plain.Replace("\n", ending, StringComparison.Ordinal);
    }

    public static bool IsLineEnding(string text) => text is "\n" or "\r\n" or "\r";
}
