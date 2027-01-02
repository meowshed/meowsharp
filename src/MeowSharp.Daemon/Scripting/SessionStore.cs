// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Scripting;

/// <summary>The sessions of all clients. One that isn't used for a while is closed. Any thread may use it.</summary>
internal sealed class SessionStore : IDisposable
{
    private static readonly TimeSpan MaxIdle = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Solution, string Name), Session> _sessions = [];
    private readonly SolutionStore _solutions;
    private readonly Journal? _journal;
    private readonly TimeProvider _time;
    private readonly ITimer _sweep;

    public SessionStore(SolutionStore solutions, Journal? journal, TimeProvider time)
    {
        _solutions = solutions;
        _journal = journal;
        _time = time;
        _sweep = time.CreateTimer(_ => Sweep(), null, SweepInterval, SweepInterval);
    }

    public async Task<RunResponse> RunAsync(RunRequest request, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var loaded = _solutions.Get(request.Path);
        var refreshing = TimeSpan.Zero;
        var reset = request.Reset;
        var isNew = false;
        while (true)
        {
            var session = request.Session is { } name ? Get(loaded, name, reset, ref isNew) : Create(loaded);
            try
            {
                if (await session.RunAsync(request.Code, RefreshAsync, TimeSpan.FromSeconds(request.TimeoutSeconds), cancellationToken).ConfigureAwait(false)
                    is { } response)
                {
                    _journal?.Write(request, response, refreshing, watch.Elapsed - refreshing);
                    return response with { Solution = loaded.Path, IsNewSession = isNew };
                }

                // While it waited, the input before it lost the session, or another request reset it.
                reset = false;
            }
            finally
            {
                if (request.Session is null)
                {
                    session.Dispose();
                }
            }
        }

        async Task<SolutionSnapshot> RefreshAsync(CancellationToken token)
        {
            var start = watch.Elapsed;
            var snapshot = await loaded.RefreshAsync(token).ConfigureAwait(false);
            refreshing += watch.Elapsed - start;
            return snapshot;
        }
    }

    public void Dispose()
    {
        _sweep.Dispose();
        lock (_gate)
        {
            foreach (var session in _sessions.Values)
            {
                session.Dispose();
            }

            _sessions.Clear();
        }
    }

    private Session Create(LoadedSolution loaded) => new(Path.GetDirectoryName(loaded.Path)!, _time);

    private Session Get(LoadedSolution loaded, string name, bool reset, ref bool isNew)
    {
        var key = (loaded.Path, name);
        lock (_gate)
        {
            if (_sessions.TryGetValue(key, out var session))
            {
                if (!session.IsStuck && !reset)
                {
                    session.Touch();
                    return session;
                }

                _sessions.Remove(key);
                session.Dispose();
            }

            isNew = true;
            return _sessions[key] = Create(loaded);
        }
    }

    private void Sweep()
    {
        CloseIdle();
        HashSet<string> used;
        lock (_gate)
        {
            // Its next request can be seconds away.
            if (_sessions.Values.Any(s => s.IsBusy))
            {
                return;
            }

            used = [.. _sessions.Keys.Select(k => k.Solution)];
        }

        _solutions.FreeMemory(used.Contains);
    }

    private void CloseIdle()
    {
        lock (_gate)
        {
            foreach (var (key, session) in _sessions.Where(s => !s.Value.IsBusy && _time.GetUtcNow() - s.Value.LastUsed > MaxIdle).ToList())
            {
                _sessions.Remove(key);
                session.Dispose();
            }
        }
    }
}
