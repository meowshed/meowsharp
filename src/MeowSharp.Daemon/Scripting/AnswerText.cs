// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace MeowSharp.Daemon.Scripting;

/// <summary>The text of an answer, up to a limit. Any thread may write to it.</summary>
internal sealed class AnswerText(int limit) : TextWriter
{
    private readonly Lock _gate = new();
    private readonly StringBuilder _text = new();
    private long _total;

    public override Encoding Encoding => Encoding.UTF8;

    /// <summary>How many characters were written, with those over the limit.</summary>
    public long Total
    {
        get
        {
            lock (_gate)
            {
                return _total;
            }
        }
    }

    public override void Write(char value) => Append([value]);

    public override void Write(string? value) => Append(value);

    public override void Write(char[] buffer, int index, int count) => Append(buffer.AsSpan(index, count));

    public override string ToString()
    {
        lock (_gate)
        {
            return _text.ToString();
        }
    }

    private void Append(ReadOnlySpan<char> value)
    {
        lock (_gate)
        {
            _total += value.Length;
            var room = limit - _text.Length;
            _text.Append(value.Length <= room ? value : value[..room]);
        }
    }
}
