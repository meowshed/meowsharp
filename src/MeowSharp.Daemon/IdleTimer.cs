// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon;

/// <summary>Fires once nothing has been connected for a while.</summary>
internal sealed class IdleTimer : IDisposable
{
    private readonly Lock _gate = new();
    private readonly TimeSpan _timeout;
    private readonly Timer _timer;
    private int _connections;

    public IdleTimer(TimeSpan timeout, Action elapsed)
    {
        _timeout = timeout;
        _timer = new Timer(_ => Elapse(elapsed), null, timeout, Timeout.InfiniteTimeSpan);
    }

    public void Connected()
    {
        lock (_gate)
        {
            _connections++;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    public void Disconnected()
    {
        lock (_gate)
        {
            if (--_connections == 0)
            {
                _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose() => _timer.Dispose();

    private void Elapse(Action elapsed)
    {
        lock (_gate)
        {
            // A client can connect while the timer fires.
            if (_connections > 0)
            {
                return;
            }
        }

        elapsed();
    }
}
