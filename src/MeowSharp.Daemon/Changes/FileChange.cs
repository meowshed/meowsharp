// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Changes;

/// <summary>What happens to one file.</summary>
/// <param name="Path">The full path.</param>
/// <param name="Before">The old text, or null for a new file.</param>
/// <param name="After">The new text, or null for a deleted file.</param>
internal sealed record FileChange(string Path, SourceText? Before, SourceText? After)
{
    public LineDiff Lines { get; } = new(Before, After);

    /// <summary>The bytes of a text in its file.</summary>
    public static byte[] Bytes(SourceText text)
    {
        var encoding = text.Encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text.ToString())];
    }
}
