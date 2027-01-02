// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

public sealed class DaemonChannelTests
{
    [Fact]
    public void Another_build_of_any_part_has_another_channel()
    {
        using var code = new TestCode();
        var (daemon, other) = (code.PathOf("MeowSharp.Daemon.dll"), code.PathOf("Other.dll"));
        File.Copy(typeof(DaemonChannel).Assembly.Location, code.PathOf("MeowSharp.Protocol.dll"));
        File.Copy(typeof(Session).Assembly.Location, daemon);
        File.WriteAllText(other, "not an assembly");
        var name = DaemonChannel.NameOf(code.Root);

        File.WriteAllText(other, "changed");
        var same = DaemonChannel.NameOf(code.Root);

        // Any assembly with another ID stands for another build.
        File.Copy(typeof(DaemonChannelTests).Assembly.Location, daemon, overwrite: true);

        Assert.Equal(16, name.Length);
        Assert.Equal(name, same);
        Assert.NotEqual(name, DaemonChannel.NameOf(code.Root));
    }
}
