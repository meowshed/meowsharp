// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace MeowSharp.Protocol;

/// <summary>Sends and receives messages over a byte stream, one JSON document per line.</summary>
/// <param name="stream">The stream, which this object owns.</param>
public sealed class MessageConnection(Stream stream) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private readonly StreamReader _reader = new(stream, leaveOpen: true);

    /// <summary>Sends one message.</summary>
    /// <typeparam name="T">The base type of the message.</typeparam>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public async Task WriteAsync<T>(T message, CancellationToken cancellationToken)
    {
        byte[] line = [.. JsonSerializer.SerializeToUtf8Bytes(message, Options), (byte)'\n'];
        await stream.WriteAsync(line, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Receives one message.</summary>
    /// <typeparam name="T">The base type of the message.</typeparam>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The message, or null when the other side has closed the connection.</returns>
    /// <exception cref="JsonException">The line isn't a message of this type.</exception>
    public async Task<T?> ReadAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        var line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        return line is null ? null : JsonSerializer.Deserialize<T>(line, Options);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _reader.Dispose();
        await stream.DisposeAsync().ConfigureAwait(false);
    }
}
