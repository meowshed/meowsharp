// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

/// <summary>Runs scripts that change a small project. The tests are in several classes so that they run at once.</summary>
public abstract class ChangeTestBase
{
    // Edit("First.cs", "old", "new") changes a text in the solution s and gives the new solution.
    protected const string Edit = """
        Document Doc(string name, Solution s) => s.Projects.SelectMany(p => p.Documents).First(d => d.Name == name);
        async Task<Solution> Edit(Solution s, string name, string old, string text)
        {
            var d = Doc(name, s);
            return d.WithText(SourceText.From((await d.GetTextAsync()).ToString().Replace(old, text))).Project.Solution;
        }
        """;

    private protected static async Task<Sandbox> CreateAsync()
    {
        var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        await RunAsync(sandbox, Edit);
        return sandbox;
    }

    private protected static async Task<string> RunAsync(Sandbox sandbox, string code)
    {
        var outcome = await sandbox.RunCodeAsync(code);
        Assert.True(outcome.ExitCode == 0, outcome.ToString());
        return outcome.Output.ReplaceLineEndings("\n");
    }
}
