// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using MeowSharp.Protocol;

const string Usage = """
    Usage: meowsharp <command>

      status [path]   Load the solution at the path, or bring it up to date, and show what is loaded.
                      The path is a solution, a project, or a directory. The default is the current one.
      stop            End the daemon.

    Every command except stop starts the daemon when it isn't running. The daemon ends by itself after
    15 minutes without commands and connections. Set MEOWSHARP_IDLE_SECONDS to change that.
    """;

const int Success = 0;
const int Failure = 1;
const int UsageError = 2;

using var cancellation = new CancellationTokenSource();

switch (args)
{
    case ["daemon"]:
        return await MeowSharp.Daemon.DaemonProcess.RunAsync().ConfigureAwait(false);

    case ["status"]:
    case ["status", _]:
        CancelOnInterrupt();
        return await StatusAsync(Path.GetFullPath(args.ElementAtOrDefault(1) ?? ".")).ConfigureAwait(false);

    case ["stop"]:
        CancelOnInterrupt();
        return await StopAsync().ConfigureAwait(false);

    case ["help" or "--help" or "-h"]:
        Console.WriteLine(Usage);
        return Success;

    default:
        await Console.Error.WriteLineAsync(Usage).ConfigureAwait(false);
        return UsageError;
}

void CancelOnInterrupt() => Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

async Task<int> StatusAsync(string path)
{
    try
    {
        await using var daemon = await DaemonConnection.OpenAsync(DaemonCommand(), cancellation.Token).ConfigureAwait(false);
        switch (await daemon.SendAsync(new StatusRequest(path), cancellation.Token).ConfigureAwait(false))
        {
            case StatusResponse status:
                Print(status);
                return Success;
            case ErrorResponse error:
                await Console.Error.WriteLineAsync(error.Message).ConfigureAwait(false);
                return Failure;
            case var other:
                throw new InvalidOperationException($"Unexpected answer {other.GetType().Name}.");
        }
    }
    catch (Exception e) when (e is IOException or TimeoutException)
    {
        await Console.Error.WriteLineAsync(e.Message).ConfigureAwait(false);
        return Failure;
    }
    catch (OperationCanceledException)
    {
        return Failure;
    }
}

async Task<int> StopAsync()
{
    await using var daemon = await DaemonConnection.TryConnectAsync(cancellation.Token).ConfigureAwait(false);
    if (daemon is null)
    {
        Console.WriteLine("The daemon isn't running.");
        return Success;
    }

    await daemon.SendAsync(new StopRequest(), cancellation.Token).ConfigureAwait(false);
    Console.WriteLine("The daemon is stopping.");
    return Success;
}

static void Print(StatusResponse status)
{
    Console.WriteLine($"{status.Path}");
    Console.WriteLine($"daemon {status.DaemonProcessId}, loaded {status.Loads} time(s)");
    foreach (var project in status.Projects)
    {
        Console.WriteLine($"  {project.Name}: {project.Documents} files, {project.Types} types");
    }

    foreach (var problem in status.Problems)
    {
        Console.WriteLine($"INCOMPLETE: {problem}");
    }
}

static ProcessStartInfo DaemonCommand()
{
    var program = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this program is unknown.");
    var start = new ProcessStartInfo(program) { WorkingDirectory = DaemonChannel.StateDirectory };
    Directory.CreateDirectory(DaemonChannel.StateDirectory);

    // Run as `dotnet meowsharp.dll`, the program is dotnet itself.
    if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
    {
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"));
    }

    start.ArgumentList.Add("daemon");
    return start;
}
