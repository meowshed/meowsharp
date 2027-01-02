// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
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
        : NameOf(AppContext.BaseDirectory);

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

    /// <summary>What .NET itself says when the daemon ends by a failure. Empty while there is none.</summary>
    public static string FailureFile => Path.Combine(StateDirectory, $"{Name}.failure");

    /// <summary>Reads <see cref="FailureFile"/>, which a running daemon keeps open.</summary>
    /// <returns>The text, or an empty one when the daemon didn't fail.</returns>
    public static string ReadFailure()
    {
        const int MaxLength = 20_000;
        try
        {
            using var reader = new StreamReader(new FileStream(FailureFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var text = new char[MaxLength];
            return new string(text, 0, reader.ReadBlock(text)).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Whether a value of <see cref="CacheVariable"/> switches the cache off.</summary>
    /// <param name="value">The value.</param>
    public static bool IsCacheOff(string value) => string.Equals(value, "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name for the build of MeowSharp in a directory.</summary>
    /// <param name="directory">Where its assemblies are.</param>
    internal static string NameOf(string directory)
    {
        // Each compilation gives a module another ID, so a client never talks to a daemon with other code. They are
        // read from the files, because a client doesn't load the daemon's.
        var build = string.Join('\n', Directory.EnumerateFiles(directory, "MeowSharp*.dll", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .Order(StringComparer.Ordinal)
            .Select(ModuleIdOf));
        var key = $"{Environment.UserDomainName}\n{Environment.UserName}\n{directory}\n{build}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..HashLength];
    }

    private static Guid ModuleIdOf(string assembly)
    {
        using var file = new PEReader(File.OpenRead(assembly));
        var metadata = file.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }
}
