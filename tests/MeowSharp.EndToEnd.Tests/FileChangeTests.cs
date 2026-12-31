// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.EndToEnd.Tests;

public sealed partial class FileChangeTests
{
    [Fact]
    public void A_diff_turns_the_old_text_into_the_new_one()
    {
        // The seed is fixed, so a failure repeats.
        var random = new Random(7);
        for (var i = 0; i < 3000; i++)
        {
            var old = Lines(random, random.Next(30));
            var @new = random.Next(4) == 0 ? Lines(random, random.Next(30)) : Mutate(random, old);

            var diff = new LineDiff(SourceText.From(string.Concat(old)), SourceText.From(string.Concat(@new)));

            Assert.Equal(@new, Patch(old, diff.ToString()));
        }
    }

    [Fact]
    public void Texts_with_nothing_in_common_are_shown_as_replaced()
    {
        string[] old = [.. Enumerable.Range(0, 3000).Select(i => $"old {i}\n")];
        string[] @new = [.. Enumerable.Range(0, 3000).Select(i => $"new {i}\n")];

        var diff = new LineDiff(SourceText.From(string.Concat(old)), SourceText.From(string.Concat(@new)));

        Assert.Equal(@new, Patch(old, diff.ToString()));
    }

    [Fact]
    public void A_failure_halfway_brings_the_old_files_back()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("It needs a directory that forbids deleting.");
            return;
        }

        var root = Directory.CreateTempSubdirectory("meowsharp-").FullName;
        var (first, locked) = (Path.Combine(root, "a.cs"), Path.Combine(root, "locked"));
        var second = Path.Combine(Directory.CreateDirectory(locked).FullName, "b.cs");
        File.WriteAllText(first, "one");
        File.WriteAllText(second, "two");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var error = Assert.Throws<IOException>(() => FileWriter.Write(
            [
                new FileChange(first, SourceText.From("one"), SourceText.From("changed")),
                new FileChange(second, SourceText.From("two"), null),
            ]));

            Assert.StartsWith("Nothing was written.", error.Message, StringComparison.Ordinal);
            Assert.Equal("one", File.ReadAllText(first));
            Assert.Equal("two", File.ReadAllText(second));
            Assert.Equal([first], Directory.GetFiles(root));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(root, recursive: true);
        }
    }

    // Few different lines, so that many of them are equal.
    private static List<string> Lines(Random random, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => $"{(char)('a' + random.Next(5))}\n")];

    private static List<string> Mutate(Random random, List<string> lines)
    {
        List<string> result = [.. lines];
        for (var i = random.Next(6); i > 0; i--)
        {
            var at = random.Next(result.Count + 1);
            if (at < result.Count && random.Next(2) == 0)
            {
                result.RemoveAt(at);
            }
            else
            {
                result.Insert(at, "new\n");
            }
        }

        return result;
    }

    private static List<string> Patch(IReadOnlyList<string> old, string diff)
    {
        var result = new List<string>();
        var next = 0;
        foreach (var line in diff.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Header().Match(line) is { Success: true } header)
            {
                var (start, count) = (Number(header, 1), Number(header, 2));
                for (var stop = count == 0 ? start : start - 1; next < stop; next++)
                {
                    result.Add(old[next]);
                }
            }
            else if (line[0] == '+')
            {
                result.Add(line[1..] + "\n");
            }
            else
            {
                Assert.Equal(old[next], line[1..] + "\n");
                if (line[0] == ' ')
                {
                    result.Add(old[next]);
                }

                next++;
            }
        }

        return [.. result, .. old.Skip(next)];
    }

    private static int Number(Match match, int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^@@ -(\d+),(\d+) \+\d+,\d+ @@$")]
    private static partial Regex Header();
}
