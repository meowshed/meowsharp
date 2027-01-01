// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Protocol;

/// <summary>A request didn't reach the daemon, so it is safe to send it again.</summary>
/// <param name="message">What happened.</param>
/// <param name="cause">The failure of the connection.</param>
public sealed class RequestNotSentException(string message, IOException cause) : IOException(message, cause);
