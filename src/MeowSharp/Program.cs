// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using MeowSharp;
using MeowSharp.Protocol;
using MeowSharp.Setup;

const string Usage = """
    Usage: meowsharp <command>

      status [path]   Load the solution at the path, or bring it up to date, and show what is loaded.
                      The path is a solution, a project, or a directory. The default is the current one.
      run [options]   Run C# from standard input against the solution and print its result.
                        --path <path>      as for status
                        --session <name>   remember what the code declares for the next run with this name
                        --reset            forget what the session remembers first
                        --timeout <sec>    stop the code after this time, 50 seconds by default
      check [path]    Show the errors and warnings that are new since an earlier point, however the code was edited.
                      It prints nothing and succeeds when there are none.
                        --start            make the code as it is now the point to compare with
      mcp             Serve the Model Context Protocol on standard input and output.
      stop            End the daemon.
      install [agent...] [--force]
                      Connect the MCP server and the skill to claude, codex, and opencode, or only to those named.
                      It keeps what you changed, unless --force is given.
      uninstall [agent...] [--force]
                      Remove what install added.
      doctor [agent...]
                      Check the .NET SDK, the daemon, and the server and the skill in each agent.
      --version       Show the version.

    Every command except stop starts the daemon when it isn't running. The daemon ends by itself after
    15 minutes without commands and connections. Set MEOWSHARP_IDLE_SECONDS to change that.
    It keeps results in a cache in your user directory. Set MEOWSHARP_CACHE to another directory, or to off.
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

    case ["run", .. var options]:
        CancelOnInterrupt();
        return await RunAsync(options).ConfigureAwait(false);

    case ["check", .. var options] when options.Except(["--start"]).Count() < 2 && !options.Except(["--start"]).Any(o => o.StartsWith('-')):
        CancelOnInterrupt();
        return await CheckAsync(Path.GetFullPath(options.FirstOrDefault(o => o != "--start") ?? "."), options.Contains("--start")).ConfigureAwait(false);

    case ["mcp"]:
        await McpServerCommand.RunAsync().ConfigureAwait(false);
        return Success;

    case ["stop"]:
        CancelOnInterrupt();
        return await StopAsync().ConfigureAwait(false);

    case ["install" or "uninstall" or "doctor", .. var options]:
        CancelOnInterrupt();
        return await SetUpAsync(args[0], options).ConfigureAwait(false);

    case ["--version"]:
        Console.WriteLine(typeof(DaemonLauncher).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]);
        return Success;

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

Task<int> StatusAsync(string path) => AskAsync(new StatusRequest(path), response =>
{
    Print((StatusResponse)response);
    return Success;
});

async Task<int> RunAsync(string[] options)
{
    var request = new RunRequest(Path.GetFullPath("."), "", null, false, RunRequest.DefaultTimeoutSeconds);
    for (var i = 0; i < options.Length; i++)
    {
        var value = options.ElementAtOrDefault(i + 1);
        switch (options[i])
        {
            case "--reset":
                request = request with { Reset = true };
                continue;
            case "--path" when value is not null:
                request = request with { Path = Path.GetFullPath(value) };
                break;
            case "--session" when value is not null:
                request = request with { Session = value };
                break;
            case "--timeout" when int.TryParse(value, out var seconds) && seconds > 0:
                request = request with { TimeoutSeconds = seconds };
                break;
            default:
                await Console.Error.WriteLineAsync($"Unexpected {options[i]}.\n\n{Usage}").ConfigureAwait(false);
                return UsageError;
        }

        i++;
    }

    request = request with { Code = await Console.In.ReadToEndAsync(cancellation.Token).ConfigureAwait(false) };
    return await AskAsync(request, response =>
    {
        var run = (RunResponse)response;
        (run.Outcome == RunOutcome.Completed ? Console.Out : Console.Error).Write(run.Text);
        foreach (var note in run.Notes)
        {
            Console.Error.WriteLine(note);
        }

        return run.Outcome == RunOutcome.Completed ? Success : Failure;
    }).ConfigureAwait(false);
}

Task<int> CheckAsync(string path, bool start) => AskAsync(new CheckRequest(path, start), response =>
{
    const int MaxShown = 50;
    var check = (CheckResponse)response;
    foreach (var problem in check.Problems)
    {
        Console.Error.WriteLine($"INCOMPLETE: {problem}");
    }

    foreach (var message in check.Messages)
    {
        Console.Error.WriteLine($"BUILD: {message}");
    }

    if (check.IsNewPoint && !start)
    {
        Console.Error.WriteLine($"There was no earlier point. What comes after the {check.Total} error(s) and warning(s) of now is new.");
    }

    foreach (var diagnostic in check.New.Take(MaxShown))
    {
        Console.WriteLine(diagnostic);
    }

    if (check.New.Count > MaxShown)
    {
        Console.WriteLine($"and {check.New.Count - MaxShown} more");
    }

    return check.New.Count == 0 && check.Problems.Count == 0 ? Success : Failure;
});

async Task<int> AskAsync(Request request, Func<Response, int> show)
{
    try
    {
        await using var daemon = await DaemonLauncher.ConnectAsync(cancellation.Token).ConfigureAwait(false);
        var response = await daemon.SendAsync(request, cancellation.Token).ConfigureAwait(false);
        if (response is not ErrorResponse error)
        {
            return show(response);
        }

        await Console.Error.WriteLineAsync(error.Message).ConfigureAwait(false);
    }
    catch (Exception e) when (e is IOException or TimeoutException)
    {
        await Console.Error.WriteLineAsync(e.Message).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
        // The user interrupted it. Closing the connection cancels the work in the daemon.
    }

    return Failure;
}

async Task<int> SetUpAsync(string command, string[] options)
{
    var force = command != "doctor" && options.Contains("--force");
    var names = force ? options.Except(["--force"]).ToArray() : options;
    if (names.FirstOrDefault(n => CodingAgent.All.All(a => a.Id != n)) is { } unknown)
    {
        await Console.Error.WriteLineAsync($"Unexpected {unknown}. The agents are {string.Join(", ", CodingAgent.All.Select(a => a.Id))}.").ConfigureAwait(false);
        return UsageError;
    }

    var agents = CodingAgent.All.Where(a => names.Length == 0 ? a.IsFound : names.Contains(a.Id)).ToList();
    if (agents.Count == 0 && command != "doctor")
    {
        await Console.Error.WriteLineAsync("No coding agent found: there is no claude, codex, or opencode in PATH.").ConfigureAwait(false);
        return Failure;
    }

    var isGood = command switch
    {
        "install" => await SetupCommand.InstallAsync(agents, force, cancellation.Token).ConfigureAwait(false),
        "uninstall" => await SetupCommand.UninstallAsync(agents, force, cancellation.Token).ConfigureAwait(false),
        _ => await SetupCommand.DoctorAsync(agents, cancellation.Token).ConfigureAwait(false),
    };
    return isGood ? Success : Failure;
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
    Console.WriteLine($"daemon {status.DaemonProcessId}, loaded {status.Loads} time(s), {status.Memory >> 20} MB of memory");
    foreach (var project in status.Projects)
    {
        Console.WriteLine($"  {project.Name}: {project.Documents} files, {project.Types} types");
    }

    foreach (var problem in status.Problems)
    {
        Console.WriteLine($"INCOMPLETE: {problem}");
    }

    if (status.NotBuilt is { } note)
    {
        Console.WriteLine(note);
    }
}
