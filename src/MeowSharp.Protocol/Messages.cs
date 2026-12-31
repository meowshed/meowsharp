// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace MeowSharp.Protocol;

/// <summary>What a client asks the daemon.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StatusRequest), "status")]
[JsonDerivedType(typeof(StopRequest), "stop")]
public abstract record Request;

/// <summary>Loads the solution at a path, or brings it up to date, and reports what is loaded.</summary>
/// <param name="Path">An absolute path of a solution, a project, or a directory in or above which one is.</param>
public sealed record StatusRequest(string Path) : Request;

/// <summary>Ends the daemon.</summary>
public sealed record StopRequest : Request;

/// <summary>What the daemon answers.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StatusResponse), "status")]
[JsonDerivedType(typeof(StoppingResponse), "stopping")]
[JsonDerivedType(typeof(ErrorResponse), "error")]
public abstract record Response;

/// <summary>What is loaded for a path.</summary>
/// <param name="DaemonProcessId">The process that answered.</param>
/// <param name="Path">The solution or project file that was loaded.</param>
/// <param name="Loads">How many times the daemon has loaded it from scratch.</param>
/// <param name="Projects">One entry for each project and target framework.</param>
/// <param name="Problems">Why answers about this solution can be incomplete. Empty when it loaded completely.</param>
public sealed record StatusResponse(
    int DaemonProcessId,
    string Path,
    int Loads,
    IReadOnlyList<LoadedProject> Projects,
    IReadOnlyList<string> Problems) : Response;

/// <summary>A project as compiled for one target framework.</summary>
/// <param name="Name">Its name, with the target framework in parentheses if it has several.</param>
/// <param name="Documents">How many C# files it compiles, without the generated ones under its obj directory.</param>
/// <param name="Types">How many types these files declare.</param>
public sealed record LoadedProject(string Name, int Documents, int Types);

/// <summary>The daemon is about to end.</summary>
public sealed record StoppingResponse : Response;

/// <summary>The daemon couldn't do what was asked.</summary>
/// <param name="Message">What failed and what to do about it.</param>
public sealed record ErrorResponse(string Message) : Response;
