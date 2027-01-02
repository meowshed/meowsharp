// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace MeowSharp.Daemon;

/// <summary>Compares the packages that a project names with those that the last restore brought.</summary>
internal static class RestoredPackages
{
    /// <summary>Why the packages of a project aren't complete, or null.</summary>
    /// <param name="projectFile">The project.</param>
    /// <param name="assetsFile">Its `project.assets.json`.</param>
    public static string? FindProblem(string projectFile, string assetsFile)
    {
        try
        {
            using var assets = JsonDocument.Parse(File.ReadAllBytes(assetsFile));
            if (!assets.RootElement.TryGetProperty("project", out var project) || !project.TryGetProperty("frameworks", out var frameworks))
            {
                return null;
            }

            var restored = frameworks.EnumerateObject()
                .SelectMany(f => f.Value.TryGetProperty("dependencies", out var packages) ? packages.EnumerateObject().Select(p => p.Name) : [])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = NamedIn(projectFile).Where(p => !restored.Contains(p)).ToList();
            return missing.Count == 0 ? null : $"These packages are not restored: {string.Join(", ", missing)}. Run `dotnet restore`.";
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return $"{assetsFile} can't be read. Run `dotnet restore`.";
        }
    }

    // One with a condition or a property may not count, and only MSBuild knows.
    private static IEnumerable<string> NamedIn(string projectFile)
    {
        try
        {
            return
            [
                .. XDocument.Load(projectFile).Descendants()
                    .Where(e => e.Name.LocalName == "PackageReference" && e.AncestorsAndSelf().All(a => a.Attribute("Condition") is null && a.Name.LocalName is not ("When" or "Otherwise")))
                    .SelectMany(e => (e.Attribute("Include")?.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Where(name => !name.Contains("$(", StringComparison.Ordinal)),
            ];
        }
        catch (XmlException)
        {
            return [];
        }
    }
}
