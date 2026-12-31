// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon;

namespace MeowSharp.EndToEnd.Tests;

public sealed class IdleTimerTests
{
    [Fact]
    public async Task It_waits_for_the_last_connection_to_close()
    {
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromMilliseconds(200);
        using var timer = new IdleTimer(timeout, fired.SetResult);
        timer.Connected();
        timer.Connected();
        timer.Disconnected();

        // The only way to see that nothing happens is to wait past the timeout.
        await Task.Delay(timeout * 3, TestContext.Current.CancellationToken);
        Assert.False(fired.Task.IsCompleted);

        timer.Disconnected();
        await fired.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
