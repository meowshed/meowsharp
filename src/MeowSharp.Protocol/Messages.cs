// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace MeowSharp.Protocol;

/// <summary>What a client asks the daemon.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StatusRequest), "status")]
[JsonDerivedType(typeof(RunRequest), "run")]
[JsonDerivedType(typeof(CheckRequest), "check")]
[JsonDerivedType(typeof(StopRequest), "stop")]
public abstract record Request;

/// <summary>Loads the solution at a path, or brings it up to date, and reports what is loaded.</summary>
/// <param name="Path">An absolute path of a solution, a project, or a directory in or above which one is.</param>
public sealed record StatusRequest(string Path) : Request;

/// <summary>Runs C# against the solution at a path.</summary>
/// <param name="Path">The same as for <see cref="StatusRequest"/>.</param>
/// <param name="Code">The statements to run. A last expression without a semicolon is the result.</param>
/// <param name="Session">The session that remembers earlier inputs, or null to remember nothing.</param>
/// <param name="Reset">Whether to forget the session's earlier inputs first.</param>
/// <param name="TimeoutSeconds">How long the code may run, without the time to load the solution.</param>
public sealed record RunRequest(string Path, string Code, string? Session, bool Reset, int TimeoutSeconds) : Request
{
    /// <summary>The time limit for clients that don't choose one. It is below the 60 seconds some MCP clients wait.</summary>
    public const int DefaultTimeoutSeconds = 50;

    /// <summary>The longest time limit: a day.</summary>
    public const int MaxTimeoutSeconds = 86_400;
}

/// <summary>Asks which errors and warnings are new since an earlier point.</summary>
/// <param name="Path">The same as for <see cref="StatusRequest"/>.</param>
/// <param name="Start">Whether the code as it is now becomes the point to compare with.</param>
public sealed record CheckRequest(string Path, bool Start) : Request;

/// <summary>Ends the daemon.</summary>
public sealed record StopRequest : Request;

/// <summary>What the daemon answers.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StatusResponse), "status")]
[JsonDerivedType(typeof(RunResponse), "run")]
[JsonDerivedType(typeof(CheckResponse), "check")]
[JsonDerivedType(typeof(StoppingResponse), "stopping")]
[JsonDerivedType(typeof(ErrorResponse), "error")]
public abstract record Response;

/// <summary>What is loaded for a path.</summary>
/// <param name="DaemonProcessId">The process that answered.</param>
/// <param name="Path">The solution or project file that was loaded.</param>
/// <param name="Loads">How many times the daemon has loaded it from scratch.</param>
/// <param name="Projects">One entry for each project and target framework.</param>
/// <param name="Problems">Why answers about this solution can be incomplete. Empty when it loaded completely.</param>
/// <param name="NotBuilt">A note about the projects that a build of the solution leaves out, if there are any.</param>
/// <param name="Memory">The memory of the daemon with all its solutions, in bytes.</param>
public sealed record StatusResponse(
    int DaemonProcessId,
    string Path,
    int Loads,
    IReadOnlyList<LoadedProject> Projects,
    IReadOnlyList<string> Problems,
    string? NotBuilt,
    long Memory) : Response;

/// <summary>A project as compiled for one target framework.</summary>
/// <param name="Name">Its name, with the target framework in parentheses if it has several.</param>
/// <param name="Documents">How many C# files it compiles, without the generated ones under its obj directory.</param>
/// <param name="Types">How many types these files declare.</param>
public sealed record LoadedProject(string Name, int Documents, int Types);

/// <summary>How a run ended.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunOutcome>))]
public enum RunOutcome
{
    /// <summary>The code ran to its end.</summary>
    Completed,

    /// <summary>The code doesn't compile. Nothing ran.</summary>
    CompileError,

    /// <summary>The code threw an exception.</summary>
    Exception,

    /// <summary>The code ran longer than allowed.</summary>
    TimedOut,
}

/// <summary>What came of a run.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Text">What the code printed and its result, or the errors.</param>
/// <param name="Notes">What the reader has to know to trust the text: incomplete loading, old values, cut output.</param>
public sealed record RunResponse(RunOutcome Outcome, string Text, IReadOnlyList<string> Notes) : Response
{
    /// <summary>The solution or project file whose session ran the code.</summary>
    public string Solution { get; init; } = "";

    /// <summary>Whether the session had no earlier inputs, so that nothing they declared exists.</summary>
    public bool IsNewSession { get; init; }
}

/// <summary>What is new since a point.</summary>
/// <param name="IsNewPoint">Whether there was nothing to compare with, so that the code as it is now became the point.</param>
/// <param name="Total">How many errors and warnings there are, old and new.</param>
/// <param name="New">The new errors and warnings with their places.</param>
/// <param name="Messages">What else a build would report since then.</param>
/// <param name="Problems">Why the answer can be incomplete.</param>
public sealed record CheckResponse(
    bool IsNewPoint,
    int Total,
    IReadOnlyList<string> New,
    IReadOnlyList<string> Messages,
    IReadOnlyList<string> Problems) : Response;

/// <summary>The daemon is about to end.</summary>
public sealed record StoppingResponse : Response;

/// <summary>The daemon couldn't do what was asked.</summary>
/// <param name="Message">What failed and what to do about it.</param>
public sealed record ErrorResponse(string Message) : Response;
