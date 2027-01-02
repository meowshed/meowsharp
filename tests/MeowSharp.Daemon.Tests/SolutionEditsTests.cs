// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Tests;

public sealed class SolutionEditsTests
{
    [Fact]
    public async Task What_no_file_can_hold_is_refused()
    {
        using var code = new TestCode(["App (net10.0)", "App (net11.0)"], ("a.cs", "class A;"), ("obj/Info.cs", "class Info;"));
        var (document, project) = (code.Document("a.cs"), code.Solution.ProjectIds[0]);
        var refused = new Dictionary<string, Solution>
        {
            ["removed from one framework"] = code.Solution.RemoveDocument(document.Id),
            ["another name"] = code.Solution.WithDocumentName(document.Id, "b.cs"),
            ["another assembly"] = code.Solution.WithProjectAssemblyName(project, "Other"),
            ["built file"] = code.Solution.WithDocumentText(code.Document("obj/Info.cs").Id, SourceText.From("class Other;")),
            ["added again"] = code.Solution.AddDocument(DocumentId.CreateNewId(project), "a.cs", "class B;"),
        };

        foreach (var (what, changed) in refused)
        {
            Assert.True(await Record.ExceptionAsync(() => code.WriteAsync(changed)) is ArgumentException, what);
        }

        Assert.Equal(["App.csproj", "a.cs", "obj/Info.cs"], code.Files());
        Assert.Equal("class A;", code.Read("a.cs"));
    }

    [Fact]
    public async Task A_source_directory_may_have_the_name_of_build_output()
    {
        using var code = new TestCode(("Models/Obj/Mesh.cs", "class Mesh;"));

        await code.WriteAsync(code.Solution.WithDocumentText(code.Document("Models/Obj/Mesh.cs").Id, SourceText.From("class Grid;")));

        Assert.Equal("class Grid;", code.Read("Models/Obj/Mesh.cs"));
    }

    [Fact]
    public async Task Only_line_breaks_become_those_of_the_file()
    {
        using var code = new TestCode(("a.cs", "class A;\r\n"));

        await code.WriteAsync(code.Solution.WithDocumentText(code.Document("a.cs").Id, SourceText.From("// \f \u2028 \u0085\nclass B;\r\n")));

        Assert.Equal("// \f \u2028 \u0085\r\nclass B;\r\n", code.Read("a.cs"));
    }

    [Fact]
    public async Task A_file_keeps_its_encoding()
    {
        using var code = new TestCode(("a.cs", "class A;"));
        var marked = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        await File.WriteAllTextAsync(code.PathOf("a.cs"), "class A;", marked, TestContext.Current.CancellationToken);
        var origin = SnapshotMarker.Mark(code.Solution.WithDocumentText(code.Document("a.cs").Id, SourceText.From("class A;", marked)));

        await code.WriteAsync(origin.WithDocumentText(code.Document("a.cs").Id, SourceText.From("class B;")));

        Assert.Equal([0xEF, 0xBB, 0xBF, .. "class B;"u8], await File.ReadAllBytesAsync(code.PathOf("a.cs"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_file_that_two_target_frameworks_changed_differently_is_refused()
    {
        using var code = new TestCode(["App(a)", "App(b)"], ("a.cs", "class A;"));
        var changed = code.Solution;
        foreach (var id in code.Solution.GetDocumentIdsWithFilePath(code.PathOf("a.cs")))
        {
            changed = changed.WithDocumentText(id, SourceText.From($"class {(id.ProjectId == code.Solution.ProjectIds[0] ? "B" : "C")};"));
        }

        var error = await Assert.ThrowsAsync<ArgumentException>(() => code.WriteAsync(changed));

        Assert.Contains("changed differently", error.Message, StringComparison.Ordinal);
        Assert.Equal("class A;", code.Read("a.cs"));
    }
}
