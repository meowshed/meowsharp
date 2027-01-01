// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Caching;

/// <summary>Results that outlive the daemon, as files in the user's directory. Any thread and process may use it.</summary>
/// <remarks>
/// It never fails: an entry that can't be read or written is missing. The name of an entry has to contain everything
/// that the entry depends on and doesn't check itself.
/// </remarks>
internal static class DiskCache
{
    private const string Extension = ".cache";
    private const long MaxBytes = 2L << 30;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    private static readonly string? Home = Environment.GetEnvironmentVariable(DaemonChannel.CacheVariable) switch
    {
        null or "" => Path.Combine(DaemonChannel.StateDirectory, "cache"),
        var value when DaemonChannel.IsCacheOff(value) => null,
        var value => value,
    };

    public static bool IsOn => Home is not null;

    /// <summary>A name for everything in the parts.</summary>
    public static string Key(params IEnumerable<string?> parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts))));

    public static T? Read<T>(string key)
        where T : class
    {
        if (Home is null)
        {
            return null;
        }

        try
        {
            var path = PathOf(key);
            if (!File.Exists(path))
            {
                return null;
            }

            var content = File.ReadAllBytes(path);
            const int Start = SHA256.HashSizeInBytes;
            if (!content.AsSpan(0, Start).SequenceEqual(SHA256.HashData(content.AsSpan(Start))))
            {
                return null;
            }

            // The time tells which entries are in use.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            using var unpacked = new GZipStream(new MemoryStream(content, Start, content.Length - Start), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(unpacked);
        }
        catch (Exception e) when (IsHarmless(e) || e is ArgumentException or JsonException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <returns>Whether the entry was written.</returns>
    public static bool Write<T>(string key, T value)
    {
        if (Home is null)
        {
            return false;
        }

        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            JsonSerializer.Serialize(gzip, value);
        }

        var body = packed.ToArray();
        try
        {
            CreateHome();

            // A reader sees the old entry or the new one, never half of it.
            var temporary = Path.Combine(Home, $"{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(temporary, [.. SHA256.HashData(body), .. body]);
            File.Move(temporary, PathOf(key), overwrite: true);
            return true;
        }
        catch (Exception e) when (IsHarmless(e))
        {
            return false;
        }
    }

    /// <summary>Removes what wasn't used for long, and the oldest entries when there is too much.</summary>
    public static void Trim()
    {
        if (!Directory.Exists(Home))
        {
            return;
        }

        try
        {
            var size = 0L;
            var files = new DirectoryInfo(Home).EnumerateFiles().Where(f => f.Extension is Extension or ".tmp").ToList();
            foreach (var file in files.OrderByDescending(f => f.LastWriteTimeUtc))
            {
                size += file.Length;
                var age = DateTime.UtcNow - file.LastWriteTimeUtc;
                if (size > MaxBytes || age > MaxAge || (file.Extension == ".tmp" && age > TimeSpan.FromHours(1)))
                {
                    file.Delete();
                }
            }
        }
        catch (Exception e) when (IsHarmless(e))
        {
        }
    }

    private static string PathOf(string key) => Path.Combine(Home!, key + Extension);

    private static void CreateHome()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Home!);
        }
        else
        {
            Directory.CreateDirectory(Home!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static bool IsHarmless(Exception e) => e is IOException or UnauthorizedAccessException;
}
