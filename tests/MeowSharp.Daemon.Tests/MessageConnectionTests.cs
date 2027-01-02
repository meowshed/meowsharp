// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.IO.Pipes;
using System.Text.Json;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

public sealed class MessageConnectionTests
{
    public static TheoryData<Request> Requests { get; } =
    [
        new StatusRequest("/a b"), new RunRequest("/a", "var s = \"é\n\";\r\n\u2028", "s", true, 5), new CheckRequest("/a", true), new StopRequest(),
    ];

    [Theory]
    [MemberData(nameof(Requests), DisableDiscoveryEnumeration = true)]
    public async Task A_request_arrives_as_it_was_sent(Request request)
    {
        await using var pipe = await Pipe.OpenAsync();

        await pipe.Writer.WriteAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(request, await pipe.Reader.ReadAsync<Request>(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_answer_keeps_what_it_says_about_the_session()
    {
        await using var pipe = await Pipe.OpenAsync();
        var answer = new RunResponse(RunOutcome.TimedOut, "a\nb", ["note"]) { Solution = "/a.slnx", IsNewSession = true };

        await pipe.Writer.WriteAsync<Response>(answer, TestContext.Current.CancellationToken);
        var found = Assert.IsType<RunResponse>(await pipe.Reader.ReadAsync<Response>(TestContext.Current.CancellationToken));

        Assert.Equal(answer with { Notes = [] }, found with { Notes = [] });
        Assert.Equal(answer.Notes, found.Notes);
    }

    [Fact]
    public async Task A_closed_connection_gives_nothing_and_other_text_is_an_error()
    {
        await using var pipe = await Pipe.OpenAsync();
        await pipe.Raw.WriteAsync("nonsense\n"u8.ToArray(), TestContext.Current.CancellationToken);
        await pipe.Writer.DisposeAsync();

        await Assert.ThrowsAsync<JsonException>(() => pipe.Reader.ReadAsync<Request>(TestContext.Current.CancellationToken));
        Assert.Null(await pipe.Reader.ReadAsync<Request>(TestContext.Current.CancellationToken));
    }

    private sealed class Pipe : IAsyncDisposable
    {
        private Pipe(Stream raw, Stream other) => (Raw, Writer, Reader) = (raw, new MessageConnection(raw), new MessageConnection(other));

        public Stream Raw { get; }

        public MessageConnection Writer { get; }

        public MessageConnection Reader { get; }

        public static async Task<Pipe> OpenAsync()
        {
            var name = $"meowsharp-{Guid.NewGuid():N}"[..26];

            // Without a buffer, a write on Windows waits for the reader, and these tests read after it.
            const int BufferSize = 4096;
            var server = new NamedPipeServerStream(
                name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, BufferSize, BufferSize);
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await Task.WhenAll(
                server.WaitForConnectionAsync(TestContext.Current.CancellationToken), client.ConnectAsync(TestContext.Current.CancellationToken));
            return new Pipe(server, client);
        }

        public async ValueTask DisposeAsync()
        {
            await Writer.DisposeAsync();
            await Reader.DisposeAsync();
        }
    }
}
