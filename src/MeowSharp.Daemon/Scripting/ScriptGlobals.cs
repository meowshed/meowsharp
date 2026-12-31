// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Scripting;

/// <summary>What a script can use by name, besides Roslyn and .NET.</summary>
public sealed class ScriptGlobals
{
    /// <summary>The code as it is on disk when the run begins.</summary>
    public Solution Solution { get; internal set; } = null!;

    /// <summary>The directory of the solution file.</summary>
    public string Root { get; internal set; } = "";

    /// <summary>Is cancelled when the time is up or the client has gone. Pass it to Roslyn's methods.</summary>
    public CancellationToken Cancellation { get; internal set; }
}
