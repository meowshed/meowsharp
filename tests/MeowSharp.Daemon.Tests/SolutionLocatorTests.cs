// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class SolutionLocatorTests : IDisposable
{
    private readonly TestCode _code = new();

    public SolutionLocatorTests() => File.Delete(_code.PathOf("App.csproj"));

    public void Dispose() => _code.Dispose();

    [Theory]
    [InlineData("All.slnx Src/App/App.csproj", "Src/App", "All.slnx")]
    [InlineData("All.slnx Part.slnf App.csproj", "", "All.slnx")]
    [InlineData("All.sln Src/Part.slnx", "Src", "Src/Part.slnx")]
    [InlineData("Src/App/App.csproj", "Src/App/Deep", "Src/App/App.csproj")]
    [InlineData("All.slnx App.csproj", "App.csproj", "App.csproj")]
    public void It_takes_the_nearest_solution_and_else_the_nearest_project(string files, string path, string expected)
    {
        foreach (var file in files.Split(' '))
        {
            _code.Write(file, "");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_code.PathOf(path))!);
        if (!File.Exists(_code.PathOf(path)))
        {
            Directory.CreateDirectory(_code.PathOf(path));
        }

        Assert.Equal(Path.GetFullPath(_code.PathOf(expected)), Path.GetFullPath(SolutionLocator.Find(_code.PathOf(path))));
    }

    [Theory]
    [InlineData("A.slnx B.slnx", "", "has several: A.slnx, B.slnx.")]
    [InlineData("a.txt", "a.txt", "is not a solution or a C# project.")]
    [InlineData("a.txt", "gone", "does not exist.")]
    public void What_it_cannot_decide_is_an_error_that_says_why(string files, string path, string expected)
    {
        foreach (var file in files.Split(' '))
        {
            _code.Write(file, "");
        }

        var error = Assert.Throws<SolutionNotFoundException>(() => SolutionLocator.Find(_code.PathOf(path)));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_directory_on_the_way_up_is_passed()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("It needs a directory that forbids reading.");
            return;
        }

        _code.Write("All.slnx", "");
        var (closed, inner) = (_code.PathOf("closed"), _code.PathOf("closed/inner"));
        Directory.CreateDirectory(inner);
        File.SetUnixFileMode(closed, UnixFileMode.UserExecute);
        try
        {
            Assert.Equal(_code.PathOf("All.slnx"), SolutionLocator.Find(inner));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
