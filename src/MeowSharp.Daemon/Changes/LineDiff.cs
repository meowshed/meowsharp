// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Changes;

/// <summary>Which lines of an old text are still there in a new one.</summary>
internal sealed class LineDiff
{
    private const int Context = 3;

    // Texts that differ more than this are shown as replaced. The work grows with the square of it.
    private const int MaxEdits = 1000;

    private readonly string[] _old;
    private readonly string[] _new;
    private readonly int[] _newOf;
    private readonly int[] _oldOf;

    /// <summary>Compares two texts. A missing text has no lines.</summary>
    public LineDiff(SourceText? old, SourceText? @new)
    {
        _old = Lines(old);
        _new = Lines(@new);
        _newOf = new int[_old.Length];
        _oldOf = new int[_new.Length];
        Array.Fill(_newOf, -1);
        Array.Fill(_oldOf, -1);

        var start = 0;
        while (start < _old.Length && start < _new.Length && _old[start] == _new[start])
        {
            Match(start, start);
            start++;
        }

        var (oldEnd, newEnd) = (_old.Length, _new.Length);
        while (oldEnd > start && newEnd > start && _old[oldEnd - 1] == _new[newEnd - 1])
        {
            Match(--oldEnd, --newEnd);
        }

        MatchMiddle(start, oldEnd - start, newEnd - start);
    }

    /// <summary>The place of an old line in the new text, or -1 when it was changed or removed.</summary>
    public int NewLineOf(int oldLine) => oldLine < _newOf.Length ? _newOf[oldLine] : -1;

    /// <summary>Whether an old and a new line belong to the same changed stretch.</summary>
    public bool AreInSameChange(int oldLine, int newLine)
    {
        if (oldLine >= _newOf.Length || newLine >= _oldOf.Length || _newOf[oldLine] >= 0 || _oldOf[newLine] >= 0)
        {
            return false;
        }

        while (oldLine >= 0 && _newOf[oldLine] < 0)
        {
            oldLine--;
        }

        while (newLine >= 0 && _oldOf[newLine] < 0)
        {
            newLine--;
        }

        return oldLine < 0 ? newLine < 0 : _newOf[oldLine] == newLine;
    }

    /// <summary>The differences in the unified format, without file names.</summary>
    public override string ToString()
    {
        var lines = Merge();
        var text = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind == ' ')
            {
                continue;
            }

            var from = Math.Max(0, i - Context);
            var last = i;
            for (var j = i; j < lines.Count && j <= last + (2 * Context) + 1; j++)
            {
                last = lines[j].Kind == ' ' ? last : j;
            }

            var hunk = lines[from..Math.Min(lines.Count, last + Context + 1)];
            var (oldCount, newCount) = (hunk.Count(l => l.Kind != '+'), hunk.Count(l => l.Kind != '-'));
            text.Append(null, $"@@ -{First(hunk[0].Old, oldCount)},{oldCount} +{First(hunk[0].New, newCount)},{newCount} @@\n");
            foreach (var line in hunk)
            {
                text.Append(null, $"{line.Kind}{line.Text}\n");
            }

            i = last + Context;
        }

        return text.ToString();
    }

    // The format counts from one, and names the line before when there is none.
    private static int First(int index, int count) => count == 0 ? index : index + 1;

    // The text after the last line break is a line only when there is something in it. It then differs from the same line
    // with a line break, and a diff says so in this way.
    private static string[] Lines(SourceText? text) =>
        text is null ? [] : [.. text.Lines.Where(l => l.Start < text.Length).Select(l => l.End == l.EndIncludingLineBreak ? $"{l}\n\\ No newline at end of file" : l.ToString())];

    private void Match(int old, int @new) => (_newOf[old], _oldOf[@new]) = (@new, old);

    private List<(char Kind, string Text, int Old, int New)> Merge()
    {
        var lines = new List<(char, string, int, int)>();
        for (var (o, n) = (0, 0); o < _old.Length || n < _new.Length;)
        {
            if (o < _old.Length && _newOf[o] < 0)
            {
                lines.Add(('-', _old[o], o++, n));
            }
            else if (n < _new.Length && _oldOf[n] < 0)
            {
                lines.Add(('+', _new[n], o, n++));
            }
            else
            {
                lines.Add((' ', _old[o], o++, n++));
            }
        }

        return lines;
    }

    // The greedy algorithm of Myers: for each number of edits, the farthest point on each diagonal, until the end is
    // reached. The points of each round are kept to walk back.
    private void MatchMiddle(int start, int oldCount, int newCount)
    {
        var center = MaxEdits + 1;
        var farthest = new int[(2 * center) + 1];
        var rounds = new List<int[]>();
        for (var edits = 0; edits <= MaxEdits; edits++)
        {
            rounds.Add(farthest[(center - edits - 1)..(center + edits + 2)]);
            for (var diagonal = -edits; diagonal <= edits; diagonal += 2)
            {
                var x = Down(farthest, center, diagonal, edits)
                    ? farthest[center + diagonal + 1]
                    : farthest[center + diagonal - 1] + 1;
                while (x < oldCount && x - diagonal < newCount && _old[start + x] == _new[start + x - diagonal])
                {
                    x++;
                }

                farthest[center + diagonal] = x;
                if (x >= oldCount && x - diagonal >= newCount)
                {
                    WalkBack(rounds, start, oldCount, newCount);
                    return;
                }
            }
        }
    }

    private void WalkBack(List<int[]> rounds, int start, int x, int y)
    {
        for (var edits = rounds.Count - 1; edits >= 0; edits--)
        {
            var center = edits + 1;
            var diagonal = x - y;
            var down = Down(rounds[edits], center, diagonal, edits);
            var before = rounds[edits][center + diagonal + (down ? 1 : -1)];
            var snake = edits == 0 ? 0 : down ? before : before + 1;
            while (x > snake)
            {
                Match(start + --x, start + --y);
            }

            (x, y) = down ? (x, y - 1) : (x - 1, y);
        }
    }

    private static bool Down(int[] farthest, int center, int diagonal, int edits) =>
        diagonal == -edits || (diagonal != edits && farthest[center + diagonal - 1] < farthest[center + diagonal + 1]);
}
