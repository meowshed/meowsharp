// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace MeowSharp.Daemon;

/// <summary>The log file of one run of the daemon. Any thread may write to it.</summary>
internal sealed class DaemonLog(string path) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly StreamWriter _writer = new(path, append: false) { AutoFlush = true };

    public void Write(string message)
    {
        lock (_gate)
        {
            _writer.WriteLine($"{DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)} {message}");
        }
    }

    public void Dispose() => _writer.Dispose();
}
