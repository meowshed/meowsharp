// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace MeowSharp.Daemon;

/// <summary>What NuGet reported at the last restore. A build repeats it, but Roslyn never sees it.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="Level">Error or Warning.</param>
/// <param name="Code">Such as NU1603.</param>
/// <param name="Text">The message.</param>
internal sealed record RestoreMessage(string Project, string? Level, string? Code, string? Text)
{
    /// <summary>The errors and warnings in a `project.assets.json`, or none when it can't be read.</summary>
    /// <param name="project">The project's name, for the text.</param>
    /// <param name="assetsFile">The file.</param>
    public static IEnumerable<RestoreMessage> Read(string project, string assetsFile)
    {
        try
        {
            using var assets = JsonDocument.Parse(File.ReadAllBytes(assetsFile));
            return assets.RootElement.TryGetProperty("logs", out var logs)
                ? [.. logs.EnumerateArray().Select(l => new RestoreMessage(project, Get(l, "level"), Get(l, "code"), Get(l, "message")))]
                : [];
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return [];
        }
    }

    /// <summary>Whether it is only a warning, so that the project is complete.</summary>
    public bool IsWarning => Level == "Warning";

    public override string ToString() => $"NuGet: {Project}: {Level} {Code}: {Text}";

    private static string? Get(JsonElement log, string name) =>
        log.TryGetProperty(name, out var value) ? value.GetString() : null;
}
