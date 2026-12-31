// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

namespace MeowSharp.Daemon.Scripting;

/// <summary>
/// What the daemon calls from the loops and functions of a script, so that one that never ends can't take the daemon
/// with it. Scripts don't call it themselves.
/// </summary>
public static class ScriptGuard
{
    private static readonly AsyncLocal<CancellationToken> Current = new();

    // How many runs are cancelled but still going. It keeps the check in a loop to one read while there are none.
    private static int _cancelledRuns;

    /// <summary>Ends the script if it was cancelled.</summary>
    public static void Loop()
    {
        if (Volatile.Read(ref _cancelledRuns) > 0)
        {
            Current.Value.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Ends the script if it was cancelled or is about to run out of stack.</summary>
    /// <exception cref="InsufficientExecutionStackException">The recursion is too deep.</exception>
    public static void Function()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        Loop();
    }

    /// <summary>Runs a script whose loops and functions end once the token is cancelled.</summary>
    internal static async Task<T> RunAsync<T>(Func<Task<T>> script, CancellationToken cancellationToken)
    {
        Current.Value = cancellationToken;
        var counted = 0;
        var registration = cancellationToken.Register(() =>
        {
            Interlocked.Increment(ref _cancelledRuns);
            Volatile.Write(ref counted, 1);
        });
        try
        {
            return await script().ConfigureAwait(false);
        }
        finally
        {
            // Disposing waits for the callback, so the count is final.
            await registration.DisposeAsync().ConfigureAwait(false);
            if (Volatile.Read(ref counted) == 1)
            {
                Interlocked.Decrement(ref _cancelledRuns);
            }
        }
    }
}
