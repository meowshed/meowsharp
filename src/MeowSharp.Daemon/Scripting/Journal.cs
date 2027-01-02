// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Scripting;

/// <summary>A local record of every run, for finding out what works and what doesn't. It is off by default.</summary>
internal sealed class Journal(string path)
{
    private const string Variable = "MEOWSHARP_JOURNAL";
    private readonly Lock _gate = new();

    /// <summary>The journal in the file that the environment names, or null.</summary>
    public static Journal? FromEnvironment() =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? new Journal(path) : null;

    public void Write(RunRequest request, RunResponse response, TimeSpan refresh, TimeSpan run)
    {
        var line = JsonSerializer.Serialize(new
        {
            time = DateTime.UtcNow,
            session = request.Session,
            outcome = response.Outcome.ToString(),
            refreshMs = (int)refresh.TotalMilliseconds,
            runMs = (int)run.TotalMilliseconds,
            answerLength = response.Text.Length,
            notes = response.Notes,
            code = request.Code,
            error = response.Outcome == RunOutcome.Completed ? null : response.Text,
        });
        lock (_gate)
        {
            try
            {
                File.AppendAllText(path, line + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The code has already run, and its answer is worth more than this record.
            }
        }
    }
}
