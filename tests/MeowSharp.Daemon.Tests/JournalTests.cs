// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

public sealed class JournalTests
{
    private static readonly string[] Names = ["outcome", "refreshMs", "runMs", "answerLength", "code", "error"];

    private static readonly RunRequest Request = new("/a", "1\n2", "s", false, 5);

    [Fact]
    public void Each_run_is_a_line()
    {
        using var code = new TestCode();
        var journal = new Journal(code.PathOf("runs.jsonl"));

        journal.Write(Request, new RunResponse(RunOutcome.Completed, "abc", ["note"]), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        journal.Write(Request, new RunResponse(RunOutcome.CompileError, "wrong", []), TimeSpan.Zero, TimeSpan.Zero);

        var lines = File.ReadAllLines(code.PathOf("runs.jsonl")).Select(l => JsonElement.Parse(l)).ToList();
        Assert.Equal(
            ["Completed 1000 2000 3 1\n2 ", "CompileError 0 0 5 1\n2 wrong"],
            lines.Select(l => string.Join(' ', Names.Select(n => l.GetProperty(n)))));
    }

    [Fact]
    public void A_journal_that_cannot_be_written_costs_no_answer()
    {
        using var code = new TestCode();

        var error = Record.Exception(() => new Journal(code.PathOf("missing/runs.jsonl"))
            .Write(Request, new RunResponse(RunOutcome.Completed, "abc", []), TimeSpan.Zero, TimeSpan.Zero));

        Assert.Null(error);
    }
}
