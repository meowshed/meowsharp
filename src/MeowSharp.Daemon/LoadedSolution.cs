// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using MeowSharp.Daemon.Caching;
using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon;

/// <summary>A solution as it was on disk when a request began.</summary>
/// <param name="Solution">The code.</param>
/// <param name="Loads">How many times it has been loaded from scratch.</param>
/// <param name="Version">A number that grows whenever the code has changed.</param>
/// <param name="Problems">Why answers can be incomplete.</param>
/// <param name="BuildMessages">What a build would also report, but not about a source file.</param>
/// <param name="NotBuilt">The files of the projects that a build of the solution leaves out.</param>
internal sealed record SolutionSnapshot(
    Solution Solution,
    int Loads,
    int Version,
    IReadOnlyList<string> Problems,
    IEnumerable<string> BuildMessages,
    IReadOnlySet<string> NotBuilt)
{
    /// <summary>A sentence about the projects that a build leaves out, or null when there are none.</summary>
    public string? NotBuiltNote => NotBuilt.Count == 0
        ? null
        : "NOT BUILT: the solution leaves these projects out of its build: "
            + string.Join(", ", NotBuilt.Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal))
            + ". DiagnosticsAsync() leaves them out too, and a search can miss code in them.";
}

/// <summary>One solution, kept in memory and brought up to date with the disk on request.</summary>
/// <remarks>
/// It compares files before each request and doesn't watch them, because a watcher loses events when many files change
/// at once, as on a branch switch. The gate lets one caller at a time do that. Snapshots are immutable.
/// </remarks>
internal sealed class LoadedSolution(string path, DaemonLog log, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private State? _state;
    private int _loads;
    private int _version;

    public string Path { get; } = path;

    /// <summary>When something last asked for the code.</summary>
    public DateTimeOffset LastUsed { get; private set; } = time.GetUtcNow();

    /// <summary>Whether the solution is in memory.</summary>
    public bool IsLoaded => _state is not null;

    public async Task<SolutionSnapshot> RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_state is null && (_state = TryRestore()) is not null)
            {
                _version++;
            }

            if (_state is null || await _state.TryUpdateAsync(cancellationToken).ConfigureAwait(false) is not { } changed)
            {
                var previous = _state;
                _state = await LoadAsync(cancellationToken).ConfigureAwait(false);
                _loads++;
                _version++;
                previous?.Dispose();
                await _state.ReadChangedTextsAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (changed)
            {
                _version++;
            }

            return new SolutionSnapshot(_state.Solution, _loads, _version, _state.Problems, [.. _state.BuildMessages], _state.NotBuilt);
        }
        finally
        {
            LastUsed = time.GetUtcNow();
            _gate.Release();
        }
    }

    /// <summary>Lets the memory go. The next request loads the solution again. A snapshot that is still in use stays.</summary>
    public void Unload()
    {
        // A request that loads it right now uses it.
        if (!_gate.Wait(0))
        {
            return;
        }

        try
        {
            if (_state is not null)
            {
                _state.Dispose();
                _state = null;
                log.Write($"Unloaded {Path}.");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _state?.Dispose();
        _gate.Dispose();
    }

    // What an earlier daemon learned from MSBuild, if it is still right.
    private State? TryRestore()
    {
        var watch = Stopwatch.StartNew();
        if (!DiskCache.IsOn || DiskCache.Read<SavedSolution>(SavedSolution.KeyOf(Path)) is not { } saved
            || !saved.IsCurrent(SourceFiles.ImportsAround(Path)))
        {
            return null;
        }

        var workspace = new AdhocWorkspace();
        try
        {
            saved.Open(workspace, Path);
            var state = new State(Path, workspace, DateTime.UtcNow, [], saved.NotBuilt, saved, earlier: null);
            log.Write($"Opened {Path} from the cache in {watch.ElapsedMilliseconds} ms.");
            return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            log.Write($"The cache of {Path} can't be used: {e.Message}");
            workspace.Dispose();
            return null;
        }
    }

    private async Task<State> LoadAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();

        // Noted before the load, so that a change during it makes the entry on disk useless.
        var imports = DiskCache.IsOn ? SourceFiles.ImportsAround(Path).ToDictionary(f => f, FileStamp.Of) : [];
        var earlier = SourceFiles.Under([System.IO.Path.GetDirectoryName(Path)!], f => ProjectScan.IsSource(f.Name));
        var workspace = MSBuildWorkspace.Create();
        var problems = new ConcurrentQueue<string>();
        using var failures = workspace.RegisterWorkspaceFailedHandler(e => problems.Enqueue(e.Diagnostic.Message));
        try
        {
            // The stamps are taken before the load, so a file that changes during it is noticed at the next request.
            var started = DateTime.UtcNow;
            if (Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                await workspace.OpenProjectAsync(Path, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await workspace.OpenSolutionAsync(Path, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var notBuilt = await SolutionBuild.FindExcludedAsync(Path, cancellationToken).ConfigureAwait(false);
            var state = new State(Path, workspace, started, problems, notBuilt, saved: null, earlier);
            state.Save(Path, imports);
            log.Write($"Loaded {Path} in {watch.ElapsedMilliseconds} ms, {state.Problems.Count} problem(s).");
            return state;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    /// <summary>What one load produced, and what the disk looked like then.</summary>
    private sealed class State : IDisposable
    {
        private static readonly FileStamp Unread = new(default, -1);

        private readonly Workspace _workspace;
        private readonly Dictionary<string, FileStamp> _inputs;
        private readonly Dictionary<string, FileStamp> _texts;
        private readonly ProjectScan _scan;
        private readonly HashSet<string> _others;
        private HashSet<string> _sources;
        private readonly ConcurrentQueue<string> _messages = [];

        public State(
            string path,
            Workspace workspace,
            DateTime started,
            IEnumerable<string> failures,
            IReadOnlySet<string> notBuilt,
            SavedSolution? saved,
            HashSet<string>? earlier)
        {
            NotBuilt = notBuilt;
            _workspace = workspace;
            (var complete, var missing) = RemoveMissingAnalyzers(workspace.CurrentSolution);
            Solution = new LocalAnalyzers().Use(complete, System.IO.Path.GetDirectoryName(path)!);
            var projectFiles = Solution.Projects.Select(p => p.FilePath).OfType<string>().Distinct().ToList();
            _scan = new ProjectScan(Solution);
            (_sources, _others) = saved is null ? _scan.List() : (saved.Sources, saved.Others);
            if (earlier is not null)
            {
                // What came during the load can be unknown to MSBuild. Left out here, it is new at the next request.
                var loaded = Solution.Projects.SelectMany(p => p.TextDocuments()).Select(d => d.FilePath).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var root = System.IO.Path.GetDirectoryName(path) + System.IO.Path.DirectorySeparatorChar;
                _sources.RemoveWhere(f => !loaded.Contains(f) && ((f.StartsWith(root, StringComparison.Ordinal) && !earlier.Contains(f)) || IsSince(f, started)));
                _others.RemoveWhere(f => !loaded.Contains(f) && IsSince(f, started));
            }

            var assets = Solution.Projects.SelectMany(PossibleAssetsFiles).Distinct().ToList();
            var analyzers = Solution.Projects.SelectMany(p => p.AnalyzerReferences).OfType<AnalyzerFileReference>().ToList();
            foreach (var analyzer in analyzers)
            {
                // It tells about a failure only once, when something first asks for the analyzers.
                analyzer.AnalyzerLoadFailed += (_, e) =>
                {
                    if (e.ErrorCode != AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers)
                    {
                        BuildDiagnostics.NoteFailure(analyzer);
                        _messages.Enqueue($"The analyzers in {analyzer.FullPath} don't load: {e.Message}");
                    }
                };
            }

            var assemblies = Solution.Projects.SelectMany(p => p.MetadataReferences).OfType<PortableExecutableReference>().Select(r => r.FilePath).OfType<string>();
            _inputs = Stamps(
                [
                    path, .. SolutionBuild.FilteredBy(path), .. projectFiles, .. assets, .. analyzers.Select(a => a.FullPath), .. assemblies, .. missing.SelectMany(m => m),
                    .. projectFiles.Select(f => System.IO.Path.GetDirectoryName(f)!).Distinct().SelectMany(SourceFiles.SharedInputsAbove),
                ],
                started);

            // Roslyn reads a text when something asks for it, which can be after the next change. The snapshot would
            // then show the future, so no text counts as read, and the first request reads them all.
            _texts = Solution.Projects.SelectMany(p => p.TextDocuments()).Select(d => d.FilePath).OfType<string>().Distinct()
                .ToDictionary(f => f, _ => Unread);

            var built = Solution.Projects.Where(p => p.FilePath is null || !notBuilt.Contains(p.FilePath)).ToList();
            var restore = built
                .SelectMany(p => PossibleAssetsFiles(p).Where(File.Exists).Take(1).SelectMany(f => RestoreMessage.Read(p.Name, f)))
                .ToList();
            foreach (var message in restore)
            {
                _messages.Enqueue(message.ToString());
            }

            // MSBuildWorkspace calls the warnings of a restore failures too, but they leave nothing out.
            var warnings = restore.Where(m => m is { IsWarning: true, Text.Length: > 0 }).Select(m => m.Text!).ToList();
            failures = failures.Where(f =>
                !warnings.Any(w => f.EndsWith(w, StringComparison.Ordinal))
                && !notBuilt.Any(p => f.Contains(p, StringComparison.Ordinal))
                && !IsAboutRepeatedFile(f));
            var problems = built.SelectMany(p => FindProblems(p).Concat(missing[p.Id].Select(DescribeMissing)).Select(text => (p.Name, Text: text)))
                .GroupBy(p => p.Text, p => p.Name)
                .Select(g => g.ToList() is [var only] ? $"{only}: {g.Key}" : $"{g.Count()} projects: {g.Key} They are {string.Join(", ", g)}.");
            Problems = [.. failures.Concat(problems).Distinct()];
        }

        public Solution Solution { get; private set; }

        public IReadOnlyList<string> Problems { get; }

        /// <summary>The files of the projects that a build of the solution leaves out.</summary>
        public IReadOnlySet<string> NotBuilt { get; }

        /// <summary>Keeps what MSBuild said for the next daemon, when it was complete.</summary>
        /// <param name="path">The solution.</param>
        /// <param name="imports">Further files that MSBuild can have read.</param>
        public void Save(string path, Dictionary<string, FileStamp> imports)
        {
            if (!DiskCache.IsOn || Problems.Count > 0)
            {
                return;
            }

            foreach (var (file, stamp) in _inputs)
            {
                imports[file] = stamp;
            }

            if (SavedSolution.Of(_workspace.CurrentSolution, imports, _sources, _others, NotBuilt) is { } saved)
            {
                DiskCache.Write(SavedSolution.KeyOf(path), saved);
            }
        }

        /// <summary>What a build would also report, but not about a source file.</summary>
        public IEnumerable<string> BuildMessages => _messages.Distinct();

        /// <summary>Brings the solution up to date with the disk.</summary>
        /// <returns>Whether anything was different, or null when the solution has to be loaded again.</returns>
        public async Task<bool?> TryUpdateAsync(CancellationToken cancellationToken)
        {
            // A file that a project names is part of it even when it is missing, so only one that was there can be lost.
            if (!TryUpdateFiles(out var changed) || _texts.Any(t => t.Value != Unread && !File.Exists(t.Key)))
            {
                return null;
            }

            return await ReadChangedTextsAsync(cancellationToken).ConfigureAwait(false) || changed;
        }

        private bool TryUpdateFiles(out bool changed)
        {
            changed = false;
            if (_inputs.Any(input => FileStamp.Of(input.Key) != input.Value))
            {
                return false;
            }

            var (sources, others) = _scan.List();
            if (!others.SetEquals(_others))
            {
                return false;
            }

            if (sources.SetEquals(_sources))
            {
                return true;
            }

            if (DefaultItems.Update(Solution, _sources, sources) is not { } updated)
            {
                return false;
            }

            foreach (var file in _sources.Except(sources))
            {
                _texts.Remove(file);
            }

            foreach (var file in sources.Except(_sources))
            {
                _texts[file] = Unread;
            }

            (Solution, _sources, changed) = (SnapshotMarker.Mark(updated), sources, true);
            return true;
        }

        /// <summary>Replaces the texts that differ from the disk.</summary>
        /// <returns>Whether there were any.</returns>
        public async Task<bool> ReadChangedTextsAsync(CancellationToken cancellationToken)
        {
            var changed = false;
            foreach (var (file, old) in _texts.ToList())
            {
                var stamp = FileStamp.Of(file);
                if (stamp == old || stamp == default)
                {
                    continue;
                }

                SourceText text;
                var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                await using (stream.ConfigureAwait(false))
                {
                    using var copy = new MemoryStream();
                    await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
                    copy.Position = 0;
                    text = SourceText.From(copy);
                }

                // A file has one document for each project and target framework that compiles it.
                foreach (var id in Solution.GetDocumentIdsWithFilePath(file))
                {
                    Solution = Solution.WithText(id, text);
                }

                _texts[file] = stamp;
                changed = true;
            }

            if (changed)
            {
                Solution = SnapshotMarker.Mark(Solution);
            }

            return changed;
        }

        public void Dispose() => _workspace.Dispose();

        // How the files look. One that changed during the load counts as unknown. A time in the future says nothing.
        private static Dictionary<string, FileStamp> Stamps(IEnumerable<string> files, DateTime started)
        {
            var now = DateTime.UtcNow;
            return files.Distinct().ToDictionary(
                f => f,
                f => FileStamp.Of(f) is var stamp && stamp.Modified >= started && stamp.Modified <= now ? new FileStamp(stamp.Modified, -1) : stamp);
        }

        // A file that is moved keeps its times, except for the one of its creation on some systems.
        private static bool IsSince(string file, DateTime started) =>
            new FileInfo(file) is var info && (info.LastWriteTimeUtc >= started || info.CreationTimeUtc >= started);

        // An additional file that a project lists twice is loaded, so no code is missing. The message names the project
        // and the file. Its words depend on the language of the system.
        private bool IsAboutRepeatedFile(string failure) => Solution.Projects
            .Where(p => failure.Contains($"'{p.FilePath}'", StringComparison.Ordinal))
            .SelectMany(p => p.AdditionalDocuments)
            .Any(d => failure.Contains($"'{d.FilePath}'", StringComparison.Ordinal));

        private static string DescribeMissing(string file) =>
            $"The analyzer {file} doesn't exist, so its diagnostics and the code it generates are missing. Build the solution.";

        // Roslyn's searches fail on a reference to a file that doesn't exist. An analyzer of the solution has none before
        // the first build.
        private static (Solution Solution, ILookup<ProjectId, string> Missing) RemoveMissingAnalyzers(Solution solution)
        {
            var missing = new List<(ProjectId Project, string File)>();
            foreach (var project in solution.Projects)
            {
                var home = System.IO.Path.GetDirectoryName(project.FilePath) ?? "/";
                var gone = project.AnalyzerReferences.Where(r => r.FullPath is { } file && !File.Exists(System.IO.Path.GetFullPath(file, home))).ToList();
                if (gone.Count > 0)
                {
                    missing.AddRange(gone.Select(r => (project.Id, System.IO.Path.GetFullPath(r.FullPath!, home))));
                    solution = solution.WithProjectAnalyzerReferences(project.Id, project.AnalyzerReferences.Except(gone));
                }
            }

            return (solution, missing.Distinct().ToLookup(m => m.Project, m => m.File));
        }

        private static IEnumerable<string> FindProblems(Project project)
        {
            if (project.Language != LanguageNames.CSharp)
            {
                yield return $"{project.Language} is not supported.";
            }
            else if (project.MetadataReferences.Count == 0)
            {
                yield return "Loaded without references. Run `dotnet restore`.";
            }
            else if (PossibleAssetsFiles(project).FirstOrDefault(File.Exists) is not { } assets)
            {
                yield return "Packages are not restored. Run `dotnet restore`.";
            }
            else if (project.FilePath is { } file && RestoredPackages.FindProblem(file, assets) is { } problem)
            {
                yield return problem;
            }
        }

        /// <summary>
        /// Where a restore writes its result. MSBuildWorkspace doesn't tell the path, but it is in the project's obj
        /// directory, and the project compiles a generated file from that directory or one below it.
        /// </summary>
        private static IEnumerable<string> PossibleAssetsFiles(Project project)
        {
            const string Name = "project.assets.json";
            if (System.IO.Path.GetDirectoryName(project.FilePath) is { } home)
            {
                yield return System.IO.Path.Combine(home, "obj", Name);
            }

            var generated = project.Documents.Select(d => d.FilePath)
                .FirstOrDefault(f => f is not null && f.EndsWith(".AssemblyInfo.cs", StringComparison.Ordinal));
            var directory = System.IO.Path.GetDirectoryName(generated);
            while (directory is not null && SourceFiles.IsBuildOutput(directory))
            {
                yield return System.IO.Path.Combine(directory, Name);
                directory = System.IO.Path.GetDirectoryName(directory);
            }
        }
    }
}
