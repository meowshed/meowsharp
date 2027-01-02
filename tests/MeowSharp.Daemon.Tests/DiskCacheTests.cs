// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Caching;

namespace MeowSharp.Daemon.Tests;

public sealed class DiskCacheTests(TestCache cache)
{
    private sealed record Entry(string Text, int[] Numbers);

    [Fact]
    public void It_gives_back_what_was_written()
    {
        var key = DiskCache.Key("test", "a");
        Assert.Null(DiskCache.Read<Entry>(key));

        Assert.True(DiskCache.Write(key, new Entry("one", [1, 2])));
        Assert.True(DiskCache.Write(key, new Entry("two", [3])));

        var found = DiskCache.Read<Entry>(key)!;
        Assert.Equal("two", found.Text);
        Assert.Equal([3], found.Numbers);
        Assert.Null(DiskCache.Read<Entry>(DiskCache.Key("testa")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(40)]
    public void A_damaged_entry_is_none(int length)
    {
        var key = DiskCache.Key("damaged", $"{length}");
        DiskCache.Write(key, new Entry("one", [1, 2]));
        var file = Path.Combine(cache.Directory, $"{key}.cache");
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..length]);

        Assert.Null(DiskCache.Read<Entry>(key));
    }

    [Fact]
    public void Entries_that_nobody_reads_go_and_the_others_stay()
    {
        string Write(string name, int daysAgo)
        {
            DiskCache.Write(DiskCache.Key(name), new Entry(name, []));
            var file = Path.Combine(cache.Directory, $"{DiskCache.Key(name)}.cache");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-daysAgo));
            return file;
        }

        var (unused, read, recent) = (Write("unused", 31), Write("read", 31), Write("recent", 29));
        var (left, other) = (Path.Combine(cache.Directory, "left.tmp"), Path.Combine(cache.Directory, "other.txt"));
        foreach (var file in new[] { left, other })
        {
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-31));
        }

        Assert.NotNull(DiskCache.Read<Entry>(DiskCache.Key("read")));
        DiskCache.Trim();

        Assert.Equal([false, true, true, false, true], new[] { unused, read, recent, left, other }.Select(File.Exists));
    }
}
