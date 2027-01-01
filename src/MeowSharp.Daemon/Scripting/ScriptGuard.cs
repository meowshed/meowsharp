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
    private static readonly AsyncLocal<Run?> Current = new();

    // How many runs are told to end and may still have code that goes on. It keeps the check in a loop to one read
    // while there are none.
    private static int _ending;

    /// <summary>Ends the script if it was told to.</summary>
    public static void Loop()
    {
        if (Volatile.Read(ref _ending) > 0)
        {
            Current.Value?.Token.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Ends the script if it was told to or is about to run out of stack.</summary>
    /// <exception cref="InsufficientExecutionStackException">The recursion is too deep.</exception>
    public static void Function()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        Loop();
    }

    /// <summary>The same as <see cref="Function"/>, as the value of a field.</summary>
    public static bool First()
    {
        Function();
        return true;
    }

    /// <summary>
    /// Runs a script whose loops and functions end once the token is cancelled, also those of tasks that it starts and
    /// leaves behind.
    /// </summary>
    internal static async Task<T> RunAsync<T>(Func<Task<T>> script, CancellationToken cancellationToken)
    {
        Current.Value = Run.Start(cancellationToken);
        return await script().ConfigureAwait(false);
    }

    /// <summary>
    /// One run with all that it started. Every task of it holds this object in its context, so the run is over when the
    /// garbage collector finds that nothing does.
    /// </summary>
    private sealed class Run
    {
        private int _isEnding;

        private Run(CancellationToken token) => Token = token;

        ~Run()
        {
            if (_isEnding == 1)
            {
                Interlocked.Decrement(ref _ending);
            }
        }

        public CancellationToken Token { get; }

        public static Run Start(CancellationToken token)
        {
            var run = new Run(token);

            // The token must not keep the run alive.
            token.UnsafeRegister(static weak => End((WeakReference<Run>)weak!), new WeakReference<Run>(run));
            return run;
        }

        private static void End(WeakReference<Run> weak)
        {
            if (weak.TryGetTarget(out var run) && Interlocked.Exchange(ref run._isEnding, 1) == 0)
            {
                Interlocked.Increment(ref _ending);
            }
        }
    }
}
