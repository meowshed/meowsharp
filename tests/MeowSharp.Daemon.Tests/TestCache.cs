// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

[assembly: AssemblyFixture(typeof(MeowSharp.Daemon.Tests.TestCache))]

namespace MeowSharp.Daemon.Tests;

/// <summary>Gives the tests a cache of their own, before anything asks for the one of the user.</summary>
public sealed class TestCache : IDisposable
{
    public TestCache()
    {
        Directory = System.IO.Directory.CreateTempSubdirectory("meowsharp-cache-").FullName;
        Environment.SetEnvironmentVariable("MEOWSHARP_CACHE", Directory);
    }

    public string Directory { get; }

    public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
}
