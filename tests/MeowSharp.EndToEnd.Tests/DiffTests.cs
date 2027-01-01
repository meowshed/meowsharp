// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class DiffTests : ChangeTestBase
{
    [Fact]
    public async Task A_diff_shows_the_code_and_the_diagnostics_and_writes_nothing()
    {
        await using var sandbox = await CreateAsync();

        var answer = await RunAsync(sandbox, "await DiffAsync(await Edit(Solution, \"First.cs\", \"First\", \"First : Missing\"))");

        Assert.Equal(
            """
            1 file(s) differ. Diagnostics: 1 new, 0 gone.
            NEW App/First.cs:1: Error CS0246: The type or namespace name 'Missing' could not be found (are you missing a using directive or an assembly reference?)
            --- App/First.cs
            +++ App/First.cs
            @@ -1,1 +1,1 @@
            -class First;
            \ No newline at end of file
            +class First : Missing;
            \ No newline at end of file

            """.Replace("App/", "", StringComparison.Ordinal),
            answer.ReplaceLineEndings("\n"));
        Assert.Equal("class First;", sandbox.Read("App/First.cs"));
    }

    [Fact]
    public async Task A_diagnostic_that_moved_is_neither_new_nor_gone()
    {
        await using var sandbox = await CreateAsync();
        const string Unused = "class First\n{\n    void A() { int x; }\n    void B() { int x; }\n}\n";
        sandbox.Write("App/First.cs", Unused);

        var moved = await RunAsync(sandbox, "await DiffAsync(await Edit(Solution, \"First.cs\", \"{\\n    void A\", \"{\\n    int _y = 1;\\n\\n    void A\"))");
        var swapped = await RunAsync(sandbox, "await DiffAsync(await Edit(Solution, \"First.cs\", \"void B() { int x; }\", \"void B() { } void C() { long x; }\"))");
        var other = await RunAsync(sandbox, """
            var fixedB = await Edit(Solution, "First.cs", "void B() { int x; }", "void B() { }");
            await DiffAsync(await Edit(fixedB, "First.cs", "class First\n{", "class First\n{\n    void Z(){ int x; }"))
            """);

        // The new field is assigned but never used, and that is the only news.
        Assert.StartsWith("1 file(s) differ. Diagnostics: 1 new, 0 gone.\nNEW First.cs:3: Warning CS0414", moved, StringComparison.Ordinal);
        Assert.StartsWith("1 file(s) differ. Diagnostics: 0 new, 0 gone.", swapped, StringComparison.Ordinal);
        Assert.StartsWith("1 file(s) differ. Diagnostics: 1 new, 1 gone.", other, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edits_made_elsewhere_since_an_earlier_input_are_shown()
    {
        await using var sandbox = await CreateAsync();
        await RunAsync(sandbox, "var before = Solution;");
        sandbox.Write("App/First.cs", "class First : Second;");
        sandbox.Write("App/Third.cs", "class Third { int _z = 1; }");

        var answer = await RunAsync(sandbox, "await DiffAsync(before, Solution)");

        Assert.StartsWith("2 file(s) differ. Diagnostics: 2 new, 0 gone.", answer, StringComparison.Ordinal);
        Assert.Contains("-class First;\n\\ No newline at end of file\n+class First : Second;", answer, StringComparison.Ordinal);
        Assert.Contains("--- /dev/null\n+++ Third.cs", answer, StringComparison.Ordinal);
    }
}
