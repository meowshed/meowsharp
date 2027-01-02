// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using MeowSharp.Daemon.Caching;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon;

/// <summary>The daemon from start to end.</summary>
public static class DaemonProcess
{
    private const string IdleVariable = "MEOWSHARP_IDLE_SECONDS";
    private static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(15);

    /// <summary>Serves clients until one asks to stop or none has been there for the idle timeout.</summary>
    /// <returns>The exit code. It is 0 also when another daemon already serves this channel.</returns>
    public static async Task<int> RunAsync()
    {
        Directory.CreateDirectory(DaemonChannel.StateDirectory);
        using var instance = TryLock();
        if (instance is null)
        {
            return 0;
        }

        using var log = new DaemonLog(DaemonChannel.LogFile);
        KeepFailure(log);
        using var stop = new CancellationTokenSource();

        // Ctrl+C and a closed terminal reach every process started from there. They are meant for the client.
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Ignore);
        using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Ignore);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });

        log.Write($"Started process {Environment.ProcessId} on {DaemonChannel.PipeName}.");
        _ = Task.Run(DiskCache.Trim);
        using var solutions = new SolutionStore(log, TimeProvider.System);
        ConsoleCapture.Install();
        using var sessions = new SessionStore(solutions, Journal.FromEnvironment(), TimeProvider.System);
        await new DaemonServer(solutions, sessions, log, IdleTimeout()).RunAsync(stop).ConfigureAwait(false);
        log.Write("Ended.");
        return 0;
    }

    // The log of a daemon that failed is gone now, and the next failure is written from the start of the file.
    private static void KeepFailure(DaemonLog log)
    {
        if (DaemonChannel.ReadFailure() is { Length: > 0 } failure)
        {
            log.Write($"The daemon before this one failed: {failure}");
        }

        using var file = new FileStream(DaemonChannel.FailureFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
    }

    private static void Ignore(PosixSignalContext context) => context.Cancel = true;

    private static TimeSpan IdleTimeout() =>
        int.TryParse(Environment.GetEnvironmentVariable(IdleVariable), out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : DefaultIdleTimeout;

    private static FileStream? TryLock()
    {
        try
        {
            return new FileStream(DaemonChannel.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
