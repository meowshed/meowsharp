// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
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
internal sealed record SolutionSnapshot(
    Solution Solution, int Loads, int Version, IReadOnlyList<string> Problems, IEnumerable<string> BuildMessages);

/// <summary>One solution, kept in memory and brought up to date with the disk on request.</summary>
/// <remarks>
/// It compares files before each request and doesn't watch them, because a watcher loses events when many files change
/// at once, as on a branch switch. The gate lets one caller at a time do that. Snapshots are immutable.
/// </remarks>
internal sealed class LoadedSolution(string path, DaemonLog log) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private State? _state;
    private int _loads;
    private int _version;

    public string Path { get; } = path;

    public async Task<SolutionSnapshot> RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_state is null || _state.StructureChanged())
            {
                var previous = _state;
                _state = await LoadAsync(cancellationToken).ConfigureAwait(false);
                _loads++;
                _version++;
                previous?.Dispose();
            }

            if (await _state.ReadChangedTextsAsync(cancellationToken).ConfigureAwait(false))
            {
                _version++;
            }

            return new SolutionSnapshot(_state.Solution, _loads, _version, _state.Problems, [.. _state.BuildMessages]);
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

    private async Task<State> LoadAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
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

            var state = new State(Path, workspace, started, problems);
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
        private readonly LocalAnalyzers _analyzers = new();
        private readonly MSBuildWorkspace _workspace;
        private readonly Dictionary<string, FileStamp> _inputs;
        private readonly Dictionary<string, FileStamp> _texts;
        private readonly HashSet<string> _sources;
        private readonly string[] _directories;
        private readonly ConcurrentQueue<string> _messages = [];

        public State(string path, MSBuildWorkspace workspace, DateTime started, IEnumerable<string> failures)
        {
            _workspace = workspace;
            Solution = _analyzers.Use(workspace.CurrentSolution, System.IO.Path.GetDirectoryName(path)!);
            var projectFiles = Solution.Projects.Select(p => p.FilePath).OfType<string>().Distinct().ToList();
            _directories = [.. projectFiles.Select(f => System.IO.Path.GetDirectoryName(f)!).Distinct()];
            _sources = SourceFiles.CSharpUnder(_directories);

            var assets = Solution.Projects.SelectMany(PossibleAssetsFiles).Distinct().ToList();
            var analyzers = Solution.Projects.SelectMany(p => p.AnalyzerReferences).OfType<AnalyzerFileReference>().ToList();
            foreach (var analyzer in analyzers)
            {
                // It tells about a failure only once, when something first asks for the analyzers.
                analyzer.AnalyzerLoadFailed += (_, e) =>
                {
                    if (e.ErrorCode != AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers)
                    {
                        _messages.Enqueue($"The analyzers in {analyzer.FullPath} don't load: {e.Message}");
                    }
                };
            }

            _inputs = Stamps([path, .. projectFiles, .. assets, .. analyzers.Select(a => a.FullPath), .. _directories.SelectMany(SourceFiles.SharedInputsAbove)],
                started);
            _texts = Stamps(Solution.Projects.SelectMany(TextDocuments).Select(d => d.FilePath).OfType<string>(), started);
            var restore = Solution.Projects
                .SelectMany(p => PossibleAssetsFiles(p).Where(File.Exists).Take(1).SelectMany(f => RestoreMessage.Read(p.Name, f)))
                .ToList();
            foreach (var message in restore)
            {
                _messages.Enqueue(message.ToString());
            }

            // MSBuildWorkspace calls the warnings of a restore failures too, but they leave nothing out.
            var warnings = restore.Where(m => m is { IsWarning: true, Text.Length: > 0 }).Select(m => m.Text!).ToList();
            failures = failures.Where(f => !warnings.Any(w => f.EndsWith(w, StringComparison.Ordinal)));
            Problems = [.. failures.Concat(Solution.Projects.SelectMany(FindProblems)).Distinct()];
        }

        public Solution Solution { get; private set; }

        public IReadOnlyList<string> Problems { get; }

        /// <summary>What a build would also report, but not about a source file.</summary>
        public IEnumerable<string> BuildMessages => _messages.Distinct();

        /// <summary>Whether a file was added or removed, or a file that MSBuild reads has changed.</summary>
        public bool StructureChanged() =>
            _inputs.Any(input => FileStamp.Of(input.Key) != input.Value)
            || !SourceFiles.CSharpUnder(_directories).SetEquals(_sources);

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
                    Solution = Solution.GetDocument(id) is not null ? Solution.WithDocumentText(id, text)
                        : Solution.GetAdditionalDocument(id) is not null ? Solution.WithAdditionalDocumentText(id, text)
                        : Solution.WithAnalyzerConfigDocumentText(id, text);
                }

                _texts[file] = stamp;
                changed = true;
            }

            return changed;
        }

        public void Dispose()
        {
            _workspace.Dispose();
            _analyzers.Dispose();
        }

        private static Dictionary<string, FileStamp> Stamps(IEnumerable<string> files, DateTime started) =>
            files.Distinct().ToDictionary(
                f => f,
                f => FileStamp.Of(f) is var stamp && stamp.Modified >= started ? new FileStamp(stamp.Modified, -1) : stamp);

        private static IEnumerable<TextDocument> TextDocuments(Project project) =>
            [.. project.Documents, .. project.AdditionalDocuments, .. project.AnalyzerConfigDocuments];

        private static IEnumerable<string> FindProblems(Project project)
        {
            if (project.Language != LanguageNames.CSharp)
            {
                yield return $"{project.Name}: {project.Language} is not supported.";
            }
            else if (project.MetadataReferences.Count == 0)
            {
                yield return $"{project.Name}: loaded without references. Run `dotnet restore`.";
            }
            else if (!PossibleAssetsFiles(project).Any(File.Exists))
            {
                yield return $"{project.Name}: packages are not restored. Run `dotnet restore`.";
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
