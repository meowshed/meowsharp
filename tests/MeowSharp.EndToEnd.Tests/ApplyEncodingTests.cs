// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class ApplyEncodingTests : ChangeTestBase
{
    [Fact]
    public async Task Encoding_and_line_endings_stay()
    {
        await using var sandbox = await CreateAsync();
        var file = Path.Combine(sandbox.Root, "App", "First.cs");
        byte[] mark = [0xEF, 0xBB, 0xBF];
        await File.WriteAllBytesAsync(file, [.. mark, .. "class First\r\n{\r\n}\r\n"u8], TestContext.Current.CancellationToken);

        await RunAsync(sandbox, "await ApplyAsync(await Edit(Solution, \"First.cs\", \"{\", \"{\\n    // é\"))");

        byte[] expected = [.. mark, .. "class First\r\n{\r\n    // é\r\n}\r\n"u8];
        Assert.Equal(expected, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_file_that_is_not_utf8_is_not_damaged()
    {
        await using var sandbox = await CreateAsync();
        var file = Path.Combine(sandbox.Root, "App", "First.cs");
        byte[] latin = [.. "class First; // "u8, 0xE9];
        await File.WriteAllBytesAsync(file, latin, TestContext.Current.CancellationToken);

        var refused = await sandbox.RunCodeAsync("await ApplyAsync(await Edit(Solution, \"First.cs\", \"First\", \"Renamed\"))");

        Assert.Contains("isn't UTF-8", refused.Error, StringComparison.Ordinal);
        Assert.Equal(latin, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
    }
}
