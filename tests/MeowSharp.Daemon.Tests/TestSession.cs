// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

/// <summary>A session over some code, in this process. A test can hold up or count the reading of the disk.</summary>
internal sealed class TestSession : IDisposable
{
    private readonly TestCode _code;

    public TestSession(params (string File, string Text)[] files)
    {
        _code = new TestCode(files);
        Session = new Session(_code.Root, TimeProvider.System);
    }

    public Session Session { get; }

    /// <summary>The version that the next reading of the disk gives.</summary>
    public int Version { get; set; } = 1;

    public int Refreshes { get; private set; }

    public Action OnRefresh { get; set; } = () => { };

    public async Task<RunResponse?> TryRunAsync(string code, TimeSpan? timeout = null, CancellationToken? cancellationToken = null) =>
        await Session.RunAsync(
            code,
            _ =>
            {
                Refreshes++;
                OnRefresh();
                return Task.FromResult(new SolutionSnapshot(_code.Solution, 1, Version, [], [], new HashSet<string>()));
            },
            timeout ?? TimeSpan.FromSeconds(30),
            cancellationToken ?? TestContext.Current.CancellationToken);

    public async Task<RunResponse> RunAsync(string code, TimeSpan? timeout = null) => (await TryRunAsync(code, timeout))!;

    /// <summary>What an input that succeeds prints.</summary>
    public async Task<string> PrintAsync(string code)
    {
        var response = await RunAsync(code);
        Assert.True(response.Outcome == RunOutcome.Completed, response.Text);
        return response.Text.TrimEnd('\n');
    }

    public void Dispose()
    {
        Session.Dispose();
        _code.Dispose();
    }
}
