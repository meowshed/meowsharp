// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace MeowSharp.EndToEnd.Tests;

/// <summary>What a command printed and how it ended.</summary>
internal sealed record Outcome(int ExitCode, string Output, string Error);

/// <summary>A project in a temporary directory, with a daemon that no other test uses.</summary>
internal sealed partial class Sandbox : IAsyncDisposable
{
    private readonly int _idleSeconds;

    public Sandbox(int idleSeconds = 60)
    {
        _idleSeconds = idleSeconds;
        Root = Directory.CreateTempSubdirectory("meowsharp-").FullName;

        // Nothing above the temporary directory may take part.
        Write("Directory.Build.props", "<Project />");
        Write("Directory.Build.targets", "<Project />");
        Write("Directory.Packages.props", "<Project />");
        Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        Write("App/First.cs", "class First;");
    }

    public string Root { get; }

    /// <summary>The name of the daemon of this test.</summary>
    public string Channel { get; } = $"test-{Guid.NewGuid():N}"[..20];

    /// <summary>Where the daemon keeps results, or `off`.</summary>
    public string CacheDirectory { get; init; } = Directory.CreateTempSubdirectory("meowsharp-cache-").FullName;

    public string Read(string file) => File.ReadAllText(Path.Combine(Root, file));

    public void Write(string file, string text)
    {
        var path = Path.Combine(Root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>An MCP client whose server runs in the project's directory.</summary>
    public Task<McpClient> McpAsync() => McpClient.CreateAsync(
        new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), "mcp"],
            WorkingDirectory = Path.Combine(Root, "App"),
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["MEOWSHARP_CHANNEL"] = Channel,
                ["MEOWSHARP_IDLE_SECONDS"] = $"{_idleSeconds}",
                ["MEOWSHARP_CACHE"] = CacheDirectory,
            },
        }),
        cancellationToken: TestContext.Current.CancellationToken);

    public Task<Outcome> StatusAsync() => MeowSharpAsync("status", Path.Combine(Root, "App"));

    /// <summary>Runs C# against the project, in the session "test" unless the options name another.</summary>
    public Task<Outcome> RunCodeAsync(string code, params string[] options) => RunAsync(
        "dotnet",
        [
            Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), "run", "--path", Path.Combine(Root, "App"),
            "--session", "test", .. options,
        ],
        code);

    public Task<Outcome> MeowSharpAsync(params string[] arguments) =>
        RunAsync("dotnet", [Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), .. arguments]);

    /// <summary>Runs a command that has to succeed.</summary>
    public async Task ExpectAsync(string program, params string[] arguments)
    {
        var outcome = await RunAsync(program, arguments);
        Assert.True(outcome.ExitCode == 0, $"{program} {string.Join(' ', arguments)}: {outcome}");
    }

    public Process Start(string program, string[] arguments, Action<ProcessStartInfo>? prepare = null)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["MEOWSHARP_CHANNEL"] = Channel;
        start.Environment["MEOWSHARP_IDLE_SECONDS"] = $"{_idleSeconds}";
        start.Environment["MEOWSHARP_CACHE"] = CacheDirectory;
        prepare?.Invoke(start);
        return Process.Start(start)!;
    }

    /// <summary>Stops the daemon and waits until it is gone.</summary>
    public async Task EndDaemonAsync()
    {
        using var daemon = Process.GetProcessById(DaemonOf(await StatusAsync()));
        await MeowSharpAsync("stop");
        await daemon.WaitForExitAsync(TestContext.Current.CancellationToken);
    }

    public static int DaemonOf(Outcome status)
    {
        var match = DaemonLine().Match(status.Output);
        Assert.True(match.Success, status.ToString());
        return int.Parse(match.Groups[1].Value, null);
    }

    public async ValueTask DisposeAsync()
    {
        await MeowSharpAsync("stop");

        // Windows doesn't delete the objects of Git, which are read-only.
        foreach (var file in Directory.EnumerateFiles(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
        if (Directory.Exists(CacheDirectory))
        {
            Directory.Delete(CacheDirectory, recursive: true);
        }
    }

    [GeneratedRegex(@"^daemon (\d+),", RegexOptions.Multiline)]
    private static partial Regex DaemonLine();

    public async Task<Outcome> RunAsync(
        string program, string[] arguments, string input = "", Action<ProcessStartInfo>? prepare = null)
    {
        using var process = Start(program, arguments, prepare);
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return new Outcome(process.ExitCode, await output, await error);
    }
}
