// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class ProjectScanTests
{
    [Theory]
    [InlineData("<Compile Include=\"../Shared/**/*.cs\" />", "../Shared/a/b.cs", true)]
    [InlineData("<Compile Include=\"..\\Shared\\*.cs\" />", "../Shared/b.cs", true)]
    [InlineData("<Compile Remove=\"x.cs\" Include='$(MSBuildThisFileDirectory)../Shared/*.cs' />", "../Shared/b.cs", true)]
    [InlineData("<Compile Include=\"$(Elsewhere)/*.cs\" />", "../Shared/b.cs", false)]
    [InlineData("<Compile Include=\"../Shared/a.cs\" />", "../Shared/b.cs", false)]
    [InlineData("<AdditionalFiles Include=\"**/*.txt\" />", "a/b.txt", true)]
    [InlineData("<AdditionalFiles Include=\"**/*.txt\" />", "a/b.md", false)]
    [InlineData("<AdditionalFiles Include=\"a.txt\" />", "b.txt", false)]
    [InlineData("<Import Sdk=\"Microsoft.NET.Sdk.Web\" />", "Pages/Home.razor", true)]
    [InlineData("", "a/.editorconfig", true)]
    [InlineData("", "a/b.cs", true)]
    [InlineData("", "a/b.txt", false)]
    [InlineData("", "obj/b.cs", false)]
    public void It_sees_what_a_project_may_take(string item, string file, bool isSeen)
    {
        using var code = new TestCode();
        using var inner = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var project = code.Write("App/App.csproj", $"<Project><ItemGroup>{item}</ItemGroup></Project>");
        var id = Microsoft.CodeAnalysis.ProjectId.CreateNewId();
        var solution = inner.CurrentSolution.AddProject(Microsoft.CodeAnalysis.ProjectInfo.Create(
            id, default, "App", "App", Microsoft.CodeAnalysis.LanguageNames.CSharp, project));
        var scan = new ProjectScan(solution);

        var added = Path.GetFullPath(code.Write(Path.Combine("App", file), ""));
        var (sources, others) = scan.List();

        Assert.Equal(isSeen, sources.Concat(others).Contains(added));
    }
}
