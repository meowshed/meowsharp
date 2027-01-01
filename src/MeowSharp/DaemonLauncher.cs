// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using MeowSharp.Protocol;

namespace MeowSharp;

/// <summary>Connects to the daemon, which is this same program with another command.</summary>
internal static class DaemonLauncher
{
    private const string JournalVariable = "MEOWSHARP_JOURNAL";

    public static Task<DaemonConnection> ConnectAsync(CancellationToken cancellationToken) =>
        DaemonConnection.OpenAsync(Command(), cancellationToken);

    private static ProcessStartInfo Command()
    {
        var program = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this program is unknown.");
        Directory.CreateDirectory(DaemonChannel.StateDirectory);
        var start = new ProcessStartInfo(program) { WorkingDirectory = DaemonChannel.StateDirectory };

        // Run as `dotnet meowsharp.dll`, the program is dotnet itself.
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"));
        }

        start.ArgumentList.Add("daemon");

        // The daemon runs in another directory, where a relative path would mean another file.
        if (Environment.GetEnvironmentVariable(JournalVariable) is { Length: > 0 } journal)
        {
            start.Environment[JournalVariable] = Path.GetFullPath(journal);
        }

        if (Environment.GetEnvironmentVariable(DaemonChannel.CacheVariable) is { Length: > 0 } cache && !DaemonChannel.IsCacheOff(cache))
        {
            start.Environment[DaemonChannel.CacheVariable] = Path.GetFullPath(cache);
        }

        return start;
    }
}
