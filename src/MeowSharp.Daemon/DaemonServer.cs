// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.IO.Pipes;
using System.Text.Json;
using MeowSharp.Daemon.Changes;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon;

/// <summary>Accepts connections and answers their requests.</summary>
internal sealed class DaemonServer(SolutionStore solutions, SessionStore sessions, DaemonLog log, TimeSpan idleTimeout)
{
    private readonly EditCheck _check = new(solutions);

    public async Task RunAsync(CancellationTokenSource stop)
    {
        using var idle = new IdleTimer(idleTimeout, () =>
        {
            log.Write("No connections for the idle timeout.");
            stop.Cancel();
        });
        var connections = new List<Task>();
        try
        {
            while (true)
            {
                var pipe = new NamedPipeServerStream(
                    DaemonChannel.PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    if (e is not (IOException or UnauthorizedAccessException))
                    {
                        throw;
                    }

                    log.Write($"Refused a connection: {e.Message}");
                    continue;
                }

                idle.Connected();
                connections.RemoveAll(c => c.IsCompleted);

                // Work that starts without waiting would keep the next client waiting.
                connections.Add(Task.Run(() => ServeAsync(pipe, idle, stop), CancellationToken.None));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            await Task.WhenAll(connections).ConfigureAwait(false);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, IdleTimer idle, CancellationTokenSource stop)
    {
        await using var messages = new MessageConnection(pipe);
        try
        {
            var next = messages.ReadAsync<Request>(stop.Token);
            while (await next.ConfigureAwait(false) is { } request)
            {
                // Reading on while the request runs is how a closed connection is noticed.
                using var disconnected = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                next = messages.ReadAsync<Request>(stop.Token);
                var work = AnswerAsync(request, disconnected.Token);
                if (await Task.WhenAny(work, next).ConfigureAwait(false) == next
                    && (!next.IsCompletedSuccessfully || await next.ConfigureAwait(false) is null))
                {
                    await disconnected.CancelAsync().ConfigureAwait(false);
                }

                await messages.WriteAsync(await work.ConfigureAwait(false), stop.Token).ConfigureAwait(false);
                if (request is StopRequest)
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException or OperationCanceledException)
        {
            log.Write($"Connection closed: {e.Message}");
        }
        finally
        {
            idle.Disconnected();
        }
    }

    private async Task<Response> AnswerAsync(Request request, CancellationToken cancellationToken)
    {
        try
        {
            return request switch
            {
                StatusRequest status => await solutions.StatusAsync(status.Path, cancellationToken).ConfigureAwait(false),
                RunRequest { TimeoutSeconds: < 1 or > RunRequest.MaxTimeoutSeconds } =>
                    new ErrorResponse($"The time limit has to be from 1 to {RunRequest.MaxTimeoutSeconds} seconds. Nothing ran."),
                RunRequest run => await sessions.RunAsync(run, cancellationToken).ConfigureAwait(false),
                CheckRequest check => await _check.RunAsync(check, cancellationToken).ConfigureAwait(false),
                StopRequest => new StoppingResponse(),
                _ => throw new InvalidOperationException($"Unknown request {request.GetType().Name}."),
            };
        }
        catch (SolutionNotFoundException e)
        {
            return new ErrorResponse(e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // One failed request must not end the daemon.
            log.Write($"Request failed: {e}");
            return new ErrorResponse($"{e.GetType().Name}: {e.Message} The daemon's log has the details: {DaemonChannel.LogFile}");
        }
    }
}
