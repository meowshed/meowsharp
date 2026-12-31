// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using MeowSharp.EndToEnd.Tests;

namespace MeowSharp.Skills.Tests;

public sealed partial class ExampleTests
{
    private static readonly string Skills = Path.Combine(AppContext.BaseDirectory, "skills");

    /// <summary>Runs all files at once, each in a project of its own.</summary>
    [Fact]
    public async Task Examples_print_what_the_skill_says()
    {
        var files = Directory.GetFiles(Skills, "*.md", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        await Task.WhenAll(files.Select(CheckAsync));
    }

    /// <summary>Runs the examples of a file one after another in one session, as a reader would.</summary>
    private static async Task CheckAsync(string file)
    {
        var text = (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        var examples = Example().Matches(text);
        Assert.NotEmpty(examples);
        Assert.Equal(Regex.Count(text, "^```csharp", RegexOptions.Multiline), examples.Count);

        await using var sandbox = new Sandbox();
        foreach (var source in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Shop")))
        {
            sandbox.Write($"Shop/{Path.GetFileName(source)}", await File.ReadAllTextAsync(source, TestContext.Current.CancellationToken));
        }

        await sandbox.ExpectAsync("dotnet", "restore", "Shop");
        foreach (Match example in examples)
        {
            var code = example.Groups["code"].Value;

            var outcome = await sandbox.RunCodeAsync(code, "--path", Path.Combine(sandbox.Root, "Shop"));

            Assert.True(outcome.ExitCode == 0 && outcome.Error.Length == 0, $"{file}\n{code}\n{outcome}");

            // The formatter of Markdown removes spaces at the end of a line, which a diff has on empty lines.
            var output = TrailingSpace().Replace(outcome.Output.ReplaceLineEndings("\n"), "");
            Assert.True(example.Groups["output"].Value == output, $"{file}\n{code}\nprints:\n{output}");
        }
    }

    [GeneratedRegex(@"[ \t]+$", RegexOptions.Multiline)]
    private static partial Regex TrailingSpace();

    // Every example is followed by what it prints.
    [GeneratedRegex(@"^```csharp\n(?<code>.*?)^```\n\n```text\n(?<output>.*?)^```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Example();
}
