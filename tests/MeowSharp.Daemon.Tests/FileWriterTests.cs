// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Tests;

public sealed class FileWriterTests
{
    [Fact]
    public void All_kinds_of_changes_are_written_and_nothing_is_left_over()
    {
        using var code = new TestCode(("a.cs", "a"), ("b.cs", "b"));

        FileWriter.Write([Change(code, "a.cs", "a", "new a"), Change(code, "b.cs", "b", null), Change(code, "sub/c.cs", null, "c")]);

        Assert.Equal(["App.csproj", "a.cs", "sub/c.cs"], code.Files());
        Assert.Equal("new a", code.Read("a.cs"));
        Assert.Equal("c", code.Read("sub/c.cs"));
    }

    [Fact]
    public void A_failure_halfway_brings_all_files_back()
    {
        using var code = new TestCode(("a.cs", "a"), ("b.cs", "b"), ("c.cs", "c"));
        new FileInfo(code.PathOf("a.cs")).IsReadOnly = !OperatingSystem.IsWindows();

        var error = Assert.Throws<IOException>(() => FileWriter.Write(
            [Change(code, "a.cs", "a", "new a"), Change(code, "b.cs", "b", null), Change(code, "d.cs", null, "d"), Change(code, "c.cs", "c", "new c")],
            Before(code, "c.cs", () => throw new IOException("The disk is full."))));

        Assert.Equal("Nothing was written. The disk is full.", error.Message);
        Assert.Equal(["App.csproj", "a.cs", "b.cs", "c.cs"], code.Files());
        Assert.Equal(["a", "b", "c"], [code.Read("a.cs"), code.Read("b.cs"), code.Read("c.cs")]);
        Assert.Equal(!OperatingSystem.IsWindows(), new FileInfo(code.PathOf("a.cs")).IsReadOnly);
    }

    [Fact]
    public void An_edit_by_somebody_else_during_the_write_survives()
    {
        using var code = new TestCode(("a.cs", "a"), ("b.cs", "b"));

        Assert.Throws<IOException>(() => FileWriter.Write(
            [Change(code, "a.cs", "a", "new a"), Change(code, "b.cs", "b", "new b")],
            Before(code, "b.cs", () => code.Write("b.cs", "by hand"))));

        Assert.Equal("a", code.Read("a.cs"));
        Assert.Equal("by hand", code.Read("b.cs"));
    }

    [Fact]
    public void A_file_that_somebody_else_creates_during_the_write_survives()
    {
        using var code = new TestCode(("a.cs", "a"));

        Assert.Throws<IOException>(() => FileWriter.Write(
            [Change(code, "a.cs", "a", "new a"), Change(code, "b.cs", null, "b")],
            Before(code, "b.cs", () => code.Write("b.cs", "by hand"))));

        Assert.Equal("a", code.Read("a.cs"));
        Assert.Equal("by hand", code.Read("b.cs"));
    }

    [Fact]
    public void A_file_that_cannot_be_brought_back_is_named_with_its_copy()
    {
        using var code = new TestCode(("a.cs", "a"), ("b.cs", "b"));

        var error = Assert.Throws<IOException>(() => FileWriter.Write(
            [Change(code, "a.cs", "a", null), Change(code, "b.cs", "b", "new b")],
            Before(code, "b.cs", () =>
            {
                // A directory takes the place of the deleted file.
                code.Write("a.cs/file", "");
                throw new IOException("The disk is full.");
            })));

        Assert.DoesNotContain("Nothing was written", error.Message, StringComparison.Ordinal);
        var copy = Assert.Single(code.Files(), f => f.EndsWith(".meowsharp-tmp", StringComparison.Ordinal));
        Assert.Equal("a", code.Read(copy));
        Assert.Contains(copy, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_paths_to_one_file_write_it_once_or_not_at_all()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need special rights.");
        using var code = new TestCode(("a.cs", "a"));
        File.CreateSymbolicLink(code.PathOf("link.cs"), code.PathOf("a.cs"));

        var different = Assert.Throws<IOException>(() => FileWriter.Write([Change(code, "a.cs", "a", "one"), Change(code, "link.cs", "a", "two")]));
        Assert.Contains("the same file", different.Message, StringComparison.Ordinal);
        Assert.Equal("a", code.Read("a.cs"));

        FileWriter.Write([Change(code, "a.cs", "a", "one"), Change(code, "link.cs", "a", "one")]);
        Assert.Equal("one", code.Read("a.cs"));
        Assert.NotNull(new FileInfo(code.PathOf("link.cs")).LinkTarget);
    }

    [Fact]
    public void Deleting_a_link_leaves_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need special rights.");
        using var code = new TestCode(("a.cs", "a"));
        File.CreateSymbolicLink(code.PathOf("link.cs"), code.PathOf("a.cs"));

        FileWriter.Write([Change(code, "link.cs", "a", null)]);

        Assert.Equal(["App.csproj", "a.cs"], code.Files());
    }

    [Fact]
    public void A_name_can_change_only_in_its_case()
    {
        using var code = new TestCode(("order.cs", "a"));

        FileWriter.Write([Change(code, "Order.cs", null, "a"), Change(code, "order.cs", "a", null)]);

        Assert.Equal(["App.csproj", "Order.cs"], code.Files());
    }

    private static FileChange Change(TestCode code, string file, string? before, string? after) =>
        new(code.PathOf(file), before is null ? null : SourceText.From(before), after is null ? null : SourceText.From(after));

    private static Action<string> Before(TestCode code, string file, Action action) => path =>
    {
        if (path == code.PathOf(file))
        {
            action();
        }
    };
}
