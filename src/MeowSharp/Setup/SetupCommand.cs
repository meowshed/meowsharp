// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using ModelContextProtocol.Client;

namespace MeowSharp.Setup;

/// <summary>Connects MeowSharp to the coding agents of the user, disconnects it, and finds what is wrong.</summary>
internal static class SetupCommand
{
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(30);

    /// <returns>Whether everything was done.</returns>
    public static Task<bool> InstallAsync(IReadOnlyList<CodingAgent> agents, bool force, CancellationToken cancellationToken) =>
        ForEachAsync(agents, async agent =>
        {
            var entry = await agent.ReadAsync(cancellationToken).ConfigureAwait(false);
            var skill = new InstalledSkill(agent.SkillsDirectory, InstalledSkill.OfThisBuild);
            var server = entry is null ? "added"
                : entry.IsSameAs(ServerEntry.Own) && entry.IsEnabled ? "already there"
                : entry.IsInstalled || force ? "replaced"
                : null;
            if (server is "replaced")
            {
                await agent.RemoveAsync(cancellationToken).ConfigureAwait(false);
            }

            if (server is "added" or "replaced")
            {
                try
                {
                    await agent.AddAsync(ServerEntry.Own, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException e) when (server is "replaced")
                {
                    throw new IOException($"{e.Message}\n    The old server is already removed. It was: {entry!.Text}", e);
                }
            }

            var state = skill.State;
            var isKept = state == SkillState.Changed && !force;
            if (!isKept && (state != SkillState.Current || !skill.IsInstalled))
            {
                skill.Write();
            }

            return
            [
                server is null
                    ? new Result(false, Kept(entry!))
                    : new Result(true, $"server {server}"),
                isKept
                    ? new Result(false, $"skill kept, because it was changed: {skill.Directory}")
                    : new Result(true, state switch
                    {
                        SkillState.Missing => "skill added",
                        SkillState.Current => "skill already there",
                        _ => "skill replaced",
                    }),
            ];
        }, "Use --force to replace what was kept.");

    /// <returns>Whether everything was done.</returns>
    public static Task<bool> UninstallAsync(IReadOnlyList<CodingAgent> agents, bool force, CancellationToken cancellationToken) =>
        ForEachAsync(agents, async agent =>
        {
            var entry = await agent.ReadAsync(cancellationToken).ConfigureAwait(false);
            var skill = new InstalledSkill(agent.SkillsDirectory, InstalledSkill.OfThisBuild);
            var removesServer = entry is not null && (entry.IsInstalled || force);
            if (removesServer)
            {
                await agent.RemoveAsync(cancellationToken).ConfigureAwait(false);
            }

            var state = skill.State;
            var removesSkill = state != SkillState.Missing && (force || (skill.IsInstalled && state != SkillState.Changed));
            if (removesSkill)
            {
                skill.Remove();
            }

            return
            [
                removesServer ? new Result(true, "server removed")
                    : entry is null ? new Result(true, "no server")
                    : new Result(false, Kept(entry)),
                removesSkill ? new Result(true, "skill removed")
                    : state == SkillState.Missing ? new Result(true, "no skill")
                    : new Result(false, $"skill kept, because it was changed or not installed by this command: {skill.Directory}"),
            ];
        }, "Use --force to remove what was kept.");

    /// <returns>Whether nothing is wrong.</returns>
    public static async Task<bool> DoctorAsync(IReadOnlyList<CodingAgent> agents, CancellationToken cancellationToken)
    {
        var sdks = File.Exists(Programs.Dotnet)
            ? (await Programs.RunAsync(Programs.Dotnet, ["--list-sdks"], cancellationToken).ConfigureAwait(false)).Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        var hasSdk = Print(".NET", sdks.Length == 0
            ? new Result(false, $"{Path.GetDirectoryName(Programs.Dotnet)} has no SDK, so no project can be loaded. Install the .NET SDK there.")
            : new Result(true, $"SDK {string.Join(", ", sdks.Select(s => s.Split(' ')[0]))}"));
        var daemon = Print("Daemon", await TryDaemonAsync(cancellationToken).ConfigureAwait(false));
        if (agents.Count == 0)
        {
            Console.WriteLine("No coding agent found.");
        }

        return await ForEachAsync(agents, async agent =>
        [
            await CheckServerAsync(agent, cancellationToken).ConfigureAwait(false),
            new InstalledSkill(agent.SkillsDirectory, InstalledSkill.OfThisBuild) is var skill && skill.State is var state && state == SkillState.Current
                ? new Result(true, "the skill is that of this build")
                : new Result(false, state switch
                {
                    SkillState.Missing => $"there is no skill. Run `meowsharp install {agent.Id}`.",
                    SkillState.Old => $"the skill is that of another build. Run `meowsharp install {agent.Id}`.",
                    _ => $"the skill was changed and can be out of date: {skill.Directory}. `meowsharp install {agent.Id} --force` replaces it.",
                }),
        ]).ConfigureAwait(false) && hasSdk && daemon;
    }

    private static string Kept(ServerEntry entry) =>
        $"server kept, because you {(entry.IsEnabled ? "set it up differently" : "disabled it")}: {entry.Text}";

    private static async Task<Result> CheckServerAsync(CodingAgent agent, CancellationToken cancellationToken)
    {
        if (await agent.ReadAsync(cancellationToken).ConfigureAwait(false) is not { } entry)
        {
            return new Result(false, $"there is no server. Run `meowsharp install {agent.Id}`.");
        }

        if (!entry.IsEnabled)
        {
            return new Result(false, $"the server is disabled: {entry.Text}");
        }

        if (entry.Command.Count == 0)
        {
            return new Result(false, $"the server has no command: {entry.Text}");
        }

        var command = string.Join(' ', entry.Command);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(StartLimit);
        try
        {
            var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = entry.Command[0], Arguments = [.. entry.Command.Skip(1)], EnvironmentVariables = entry.Environment.ToDictionary(v => v.Key, string? (v) => v.Value) });
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: limit.Token).ConfigureAwait(false);
            var tools = await client.ListToolsAsync(cancellationToken: limit.Token).ConfigureAwait(false);
            return tools.All(t => t.Name != "csharp") ? new Result(false, $"the server has no tool `csharp`: {command}")
                : entry.IsSameAs(ServerEntry.Own) ? new Result(true, "the server starts")
                : new Result(true, $"the server starts, but it isn't this copy of MeowSharp: {command}");
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            // Whatever the reason is, the answer is the same: this command doesn't give a server.
            return new Result(false, $"the server doesn't start: {command}\n    {e.Message.ReplaceLineEndings("\n    ")}");
        }
    }

    private static async Task<Result> TryDaemonAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var daemon = await DaemonLauncher.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return new Result(true, "starts");
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            return new Result(false, e.Message);
        }
    }

    private static async Task<bool> ForEachAsync(
        IReadOnlyList<CodingAgent> agents, Func<CodingAgent, Task<Result[]>> work, string? advice = null)
    {
        var isGood = true;
        foreach (var agent in agents)
        {
            Result[] results;
            try
            {
                results = await work(agent).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                results = [new Result(false, e.Message)];
                advice = null;
            }

            foreach (var result in results)
            {
                isGood &= Print(agent.Title, result);
            }
        }

        if (!isGood && advice is not null)
        {
            Console.WriteLine(advice);
        }

        return isGood;
    }

    private static bool Print(string subject, Result result)
    {
        Console.WriteLine($"{(result.IsGood ? "ok     " : "PROBLEM")} {subject}: {result.Text}");
        return result.IsGood;
    }

    private sealed record Result(bool IsGood, string Text);
}
