// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;

namespace MeowSharp.Protocol;

/// <summary>Where a client finds the daemon: one channel for each user and build of MeowSharp.</summary>
public static class DaemonChannel
{
    /// <summary>The environment variable that replaces the default name, so that a test gets a daemon of its own.</summary>
    public const string NameVariable = "MEOWSHARP_CHANNEL";

    /// <summary>The environment variable that moves the cache to another directory, or switches it off with `off`.</summary>
    public const string CacheVariable = "MEOWSHARP_CACHE";

    // A Unix socket path is limited to about 104 bytes, so the name stays short.
    private const int HashLength = 16;

    /// <summary>The name that separates this daemon from those of other users and builds.</summary>
    public static string Name { get; } = Environment.GetEnvironmentVariable(NameVariable) is { Length: > 0 } name
        ? name
        : DefaultName();

    /// <summary>The pipe on which the daemon listens.</summary>
    /// <remarks>
    /// On Unix this is a path under /tmp and not under TMPDIR, because an agent's sandbox can change TMPDIR and its
    /// client would then look in another place.
    /// </remarks>
    public static string PipeName => OperatingSystem.IsWindows() ? $"meowsharp-{Name}" : $"/tmp/meowsharp-{Name}.sock";

    /// <summary>The directory for the daemon's lock and log.</summary>
    public static string StateDirectory => Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create),
        "meowsharp");

    /// <summary>The file that the running daemon holds locked.</summary>
    public static string LockFile => Path.Combine(StateDirectory, $"{Name}.lock");

    /// <summary>The daemon's log.</summary>
    public static string LogFile => Path.Combine(StateDirectory, $"{Name}.log");

    /// <summary>Whether a value of <see cref="CacheVariable"/> switches the cache off.</summary>
    /// <param name="value">The value.</param>
    public static bool IsCacheOff(string value) => string.Equals(value, "off", StringComparison.OrdinalIgnoreCase);

    private static string DefaultName()
    {
        // The module ID differs between builds, so a client never talks to a daemon with another protocol.
        var build = typeof(DaemonChannel).Module.ModuleVersionId;
        var key = $"{Environment.UserDomainName}\n{Environment.UserName}\n{AppContext.BaseDirectory}\n{build}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..HashLength];
    }
}
