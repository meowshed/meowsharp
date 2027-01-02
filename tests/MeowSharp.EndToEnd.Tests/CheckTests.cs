// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class CheckTests
{
    [Fact]
    public async Task Only_what_is_new_since_the_point_is_shown_until_it_is_fixed()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/First.cs", "class First { public int Size() { int unused; return 1; } }");
        sandbox.Write("App/User.cs", "class User { int Get() => new First().Size(); }");
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertSilent(await CheckAsync(sandbox, "--start"));

        // The old warning moves, and a good edit brings nothing.
        sandbox.Write("App/First.cs", "// A comment.\n\nclass First { public int Size() { int unused; return 1; } }");
        AssertSilent(await CheckAsync(sandbox));

        // The edit of one file breaks another one.
        sandbox.Write("App/First.cs", "class First { public int Length() { int unused; return 1; } }");
        var broken = await CheckAsync(sandbox);
        Assert.Equal(1, broken.ExitCode);
        Assert.StartsWith("User.cs:1: Error CS1061: ", broken.Output, StringComparison.Ordinal);
        Assert.Single(broken.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));

        // A new daemon knows the point.
        await sandbox.EndDaemonAsync();
        Assert.Equal(broken.Output, (await CheckAsync(sandbox)).Output);

        sandbox.Write("App/User.cs", "class User { int Get() => new First().Length(); }");
        AssertSilent(await CheckAsync(sandbox));
    }

    [Fact]
    public async Task A_second_warning_with_the_same_words_is_new()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/First.cs", "class First { void A() { int unused; } }");
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertSilent(await CheckAsync(sandbox, "--start"));

        sandbox.Write("App/First.cs", "class First\n{\n    void A() { int unused; }\n    void B() { int unused; }\n}");

        var answer = await CheckAsync(sandbox);
        Assert.Equal(1, answer.ExitCode);
        Assert.Single(answer.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task A_point_that_the_cache_cannot_take_replaces_the_old_one()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("It needs a directory that forbids writing.");
            return;
        }

        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertSilent(await CheckAsync(sandbox, "--start"));
        sandbox.Write("App/First.cs", "class First { void A() { int unused; } }");
        File.SetUnixFileMode(sandbox.CacheDirectory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            AssertSilent(await CheckAsync(sandbox, "--start"));
            AssertSilent(await CheckAsync(sandbox));
        }
        finally
        {
            File.SetUnixFileMode(sandbox.CacheDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Without_a_point_or_a_complete_load_it_is_not_silent()
    {
        await using var sandbox = new Sandbox();
        var incomplete = await CheckAsync(sandbox, "--start");
        await using var other = new Sandbox();
        await other.ExpectAsync("dotnet", "restore", "App");
        var first = await CheckAsync(other);
        var second = await CheckAsync(other);

        Assert.Equal(1, incomplete.ExitCode);
        Assert.Contains("INCOMPLETE", incomplete.Error, StringComparison.Ordinal);
        Assert.Equal(0, first.ExitCode);
        Assert.Contains("There was no earlier point", first.Error, StringComparison.Ordinal);
        AssertSilent(second);
    }

    private static Task<Outcome> CheckAsync(Sandbox sandbox, params string[] options) =>
        sandbox.MeowSharpAsync(["check", Path.Combine(sandbox.Root, "App"), .. options]);

    private static void AssertSilent(Outcome outcome) => Assert.Equal(new Outcome(0, "", ""), outcome);
}
