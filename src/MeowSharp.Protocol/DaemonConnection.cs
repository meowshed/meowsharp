// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.IO.Pipes;

namespace MeowSharp.Protocol;

/// <summary>A client's connection to the daemon. While it is open, the daemon doesn't end for being idle.</summary>
public sealed class DaemonConnection : IAsyncDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(50);

    private readonly MessageConnection _messages;

    private DaemonConnection(Stream pipe) => _messages = new MessageConnection(pipe);

    /// <summary>Connects to the daemon, and starts it first if it isn't running.</summary>
    /// <param name="daemon">How to start the daemon.</param>
    /// <param name="cancellationToken">Cancels the attempt.</param>
    /// <exception cref="TimeoutException">The daemon didn't start.</exception>
    public static async Task<DaemonConnection> OpenAsync(ProcessStartInfo daemon, CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        Process? started = null;
        try
        {
            while (true)
            {
                if (await TryConnectAsync(cancellationToken).ConfigureAwait(false) is { } connection)
                {
                    return connection;
                }

                if (waited.Elapsed > StartTimeout)
                {
                    throw new TimeoutException(
                        $"The daemon didn't start within {StartTimeout.TotalSeconds} seconds. If MeowSharp was updated, "
                        + $"start this program again. Otherwise see {DaemonChannel.LogFile}.");
                }

                // A daemon that lost the race for the lock, or that found one about to end, exits. Then try again.
                if (started is null or { HasExited: true })
                {
                    started?.Dispose();
                    started = Start(daemon);
                }

                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            started?.Dispose();
        }
    }

    /// <summary>Connects to the daemon if it is running.</summary>
    /// <param name="cancellationToken">Cancels the attempt.</param>
    /// <returns>The connection, or null when no daemon is running.</returns>
    public static async Task<DaemonConnection?> TryConnectAsync(CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(
            ".",
            DaemonChannel.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
            return new DaemonConnection(pipe);
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch (UnauthorizedAccessException e)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new IOException($"{DaemonChannel.PipeName} belongs to another user.", e);
        }
    }

    /// <summary>Sends a request and waits for the answer.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Stops waiting. Close the connection to cancel the work in the daemon.</param>
    /// <exception cref="RequestNotSentException">The daemon had already ended. It did nothing with the request.</exception>
    /// <exception cref="IOException">The daemon ended before it answered. It may have done a part of the work.</exception>
    public async Task<Response> SendAsync(Request request, CancellationToken cancellationToken)
    {
        try
        {
            await _messages.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            // Only a whole line is a request, so the daemon didn't run it.
            throw new RequestNotSentException($"The daemon had already ended. See {DaemonChannel.LogFile}.", e);
        }

        Response? response;
        IOException? cause = null;
        try
        {
            response = await _messages.ReadAsync<Response>(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            (response, cause) = (null, e);
        }

        var effects = request is RunRequest ? " The code may have run and changed files. Variables of the session are gone." : "";
        if (response is not null)
        {
            return response;
        }

        var failure = DaemonChannel.ReadFailure().Split('\n')[0].Trim();
        var reason = failure.Length == 0 ? "." : $": {failure}";
        throw new IOException($"The daemon ended before it answered{reason}{effects} See {DaemonChannel.LogFile}.", cause);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _messages.DisposeAsync();

    private static Process Start(ProcessStartInfo daemon)
    {
        // The daemon must not hold on to the client's output, which someone may be reading to its end, nor end with the
        // client's terminal.
        daemon.UseShellExecute = false;
        daemon.CreateNoWindow = true;
        daemon.StartDetached = true;
        daemon.InheritedHandles = [];
        using var failure = File.OpenHandle(DaemonChannel.FailureFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        daemon.StandardErrorHandle = failure;
        return Process.Start(daemon) ?? throw new InvalidOperationException("The daemon process didn't start.");
    }
}
