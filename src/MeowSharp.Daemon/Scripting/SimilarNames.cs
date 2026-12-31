// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Scripting;

/// <summary>Finds the names that somebody probably meant.</summary>
internal static class SimilarNames
{
    private const int MaxNames = 8;

    /// <summary>The items with the names most similar to the wanted one, the best first.</summary>
    public static IEnumerable<T> MostSimilar<T>(this IEnumerable<T> items, string wanted, Func<T, string> name) => items
        .OrderBy(i => Distance(name(i), wanted)).ThenBy(name, StringComparer.Ordinal)
        .Take(MaxNames);

    /// <summary>The edit distance of two names, less for names that contain one another.</summary>
    private static int Distance(string candidate, string wanted)
    {
        var row = Enumerable.Range(0, wanted.Length + 1).ToArray();
        for (var i = 1; i <= candidate.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= wanted.Length; j++)
            {
                var same = char.ToUpperInvariant(candidate[i - 1]) == char.ToUpperInvariant(wanted[j - 1]);
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (same ? 0 : 1)));
            }
        }

        var contained = candidate.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || wanted.Contains(candidate, StringComparison.OrdinalIgnoreCase);
        return contained ? row[^1] / 3 : row[^1];
    }
}
