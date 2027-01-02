// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class SolutionBuildTests
{
    private const string Solution = """
        <Solution>
          <Project Path="One/One.csproj" />
          <Project Path="Two/Two.csproj"><Build Project="false" /></Project>
          <Project Path="Three/Three.csproj"><Build Solution="Release|*" Project="false" /></Project>
        </Solution>
        """;

    [Theory]
    [InlineData("All.slnx")]
    [InlineData("Part/Some.slnf")]
    public async Task It_finds_what_a_build_without_options_leaves_out(string path)
    {
        using var code = new TestCode();
        code.Write("All.slnx", Solution);
        code.Write("Part/Some.slnf", """{"solution":{"path":"..\\All.slnx","projects":[]}}""");

        var excluded = await SolutionBuild.FindExcludedAsync(code.PathOf(path), TestContext.Current.CancellationToken);

        Assert.Equal([Path.GetFullPath(code.PathOf("Two/Two.csproj"))], excluded);
    }

    [Fact]
    public async Task A_project_leaves_nothing_out()
    {
        using var code = new TestCode();

        Assert.Empty(await SolutionBuild.FindExcludedAsync(code.PathOf("App.csproj"), TestContext.Current.CancellationToken));
    }
}
