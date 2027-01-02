// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Text;
using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host;

namespace MeowSharp.Daemon.Caching;

/// <summary>A file of a project. Its text isn't kept.</summary>
internal sealed record SavedFile(string Name, IReadOnlyList<string> Folders, string Path);

/// <summary>A reference to an assembly or to a project.</summary>
/// <param name="Target">The path of the assembly or the ID of the project.</param>
/// <param name="Aliases">The names after `extern alias`.</param>
/// <param name="EmbedTypes">Whether to embed interop types.</param>
internal sealed record SavedReference(string Target, IReadOnlyList<string> Aliases, bool EmbedTypes);

/// <summary>What MSBuild said about a project.</summary>
internal sealed record SavedProject(
    Guid Id,
    string Name,
    string AssemblyName,
    string FilePath,
    string? OutputFilePath,
    string? OutputRefFilePath,
    string? AssemblyPath,
    string? GeneratedFilesDirectory,
    string? DefaultNamespace,
    SavedOptions Options,
    IReadOnlyList<SavedFile> Documents,
    IReadOnlyList<SavedFile> AdditionalDocuments,
    IReadOnlyList<SavedFile> AnalyzerConfigDocuments,
    IReadOnlyList<SavedReference> ProjectReferences,
    IReadOnlyList<SavedReference> MetadataReferences,
    IReadOnlyList<string> Analyzers);

/// <summary>What MSBuild said about a solution, and the files that it read for that.</summary>
/// <param name="Inputs">The files that decide what the solution consists of, and how they looked.</param>
/// <param name="Sources">The C# files below the directories of the projects.</param>
/// <param name="Others">The other files that <see cref="ProjectScan"/> lists.</param>
/// <param name="NotBuilt">The projects that a build of the solution leaves out.</param>
/// <param name="Projects">The projects.</param>
internal sealed record SavedSolution(
    Dictionary<string, FileStamp> Inputs,
    HashSet<string> Sources,
    HashSet<string> Others,
    HashSet<string> NotBuilt,
    IReadOnlyList<SavedProject> Projects)
{
    // Properties of a build can come from the environment.
    private static readonly string[] BuildVariables =
        ["Configuration", "Platform", "TargetFramework", "CI", "ContinuousIntegrationBuild", "TF_BUILD", "GITHUB_ACTIONS", "VersionSuffix"];

    private static readonly string[] BuildVariablePrefixes = ["MSBUILD", "DOTNET_", "NUGET_"];

    /// <summary>The name of the entry for a solution with this program, SDK, and environment.</summary>
    public static string KeyOf(string path)
    {
        // The runtime is in shared/Microsoft.NETCore.App/<version> below the root.
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var sdks = new[] { Path.GetFullPath("../../..", runtime), Environment.GetEnvironmentVariable("DOTNET_ROOT") }
            .OfType<string>()
            .Select(root => Path.Combine(root, "sdk"))
            .Where(Directory.Exists)
            .SelectMany(Directory.GetDirectories)
            .Order(StringComparer.Ordinal);
        var variables = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Select(v => (Name: (string)v.Key, v.Value))
            .Where(v => BuildVariables.Contains(v.Name, StringComparer.OrdinalIgnoreCase)
                || BuildVariablePrefixes.Any(p => v.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .Select(v => $"{v.Name}={v.Value}")
            .Order(StringComparer.Ordinal);
        return DiskCache.Key(
        [
            "solution",
            path,
            $"{typeof(SavedSolution).Module.ModuleVersionId}",
            $"{typeof(Workspace).Module.ModuleVersionId}",
            .. sdks,
            .. variables,
        ]);
    }

    /// <summary>The solution in a form that can be stored, or null when a part of it can't.</summary>
    public static SavedSolution? Of(
        Solution solution, Dictionary<string, FileStamp> inputs, HashSet<string> sources, HashSet<string> others, IReadOnlySet<string> notBuilt)
    {
        var projects = solution.Projects.Select(Of).ToList();
        return projects.Contains(null) ? null : new SavedSolution(inputs, sources, others, [.. notBuilt], projects!);
    }

    /// <summary>Whether each file that MSBuild read still looks the same and every file of the solution exists.</summary>
    /// <param name="inputs">The files that MSBuild would read now.</param>
    public bool IsCurrent(IEnumerable<string> inputs) =>
        inputs.All(Inputs.ContainsKey)
        && Inputs.All(i => FileStamp.Of(i.Key) == i.Value)
        && Projects.SelectMany(p => p.Documents.Concat(p.AdditionalDocuments).Concat(p.AnalyzerConfigDocuments))
            .Where(f => !Sources.Contains(f.Path))
            .All(f => File.Exists(f.Path));

    /// <summary>Opens the solution in a workspace, as MSBuildWorkspace would.</summary>
    public void Open(AdhocWorkspace workspace, string path)
    {
        var loader = workspace.Services.GetRequiredService<IAnalyzerService>().GetLoader();
        var analyzers = new Dictionary<string, AnalyzerReference>(StringComparer.Ordinal);
        var assemblies = new Dictionary<string, PortableExecutableReference>(StringComparer.Ordinal);
        workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), path, Projects.Select(Open)));

        ProjectInfo Open(SavedProject project)
        {
            var id = ProjectId.CreateFromSerialized(project.Id);
            return ProjectInfo.Create(
                    id,
                    VersionStamp.Create(),
                    project.Name,
                    project.AssemblyName,
                    LanguageNames.CSharp,
                    project.FilePath,
                    project.OutputFilePath,
                    project.Options.ToCompilationOptions(Path.GetDirectoryName(project.FilePath)!),
                    project.Options.ToParseOptions(),
                    Files(id, project.Documents),
                    project.ProjectReferences.Select(r =>
                        new ProjectReference(ProjectId.CreateFromSerialized(Guid.Parse(r.Target)), [.. r.Aliases], r.EmbedTypes)),
                    project.MetadataReferences.Select(Assembly),
                    project.Analyzers.Select(Analyzer),
                    Files(id, project.AdditionalDocuments),
                    isSubmission: false,
                    hostObjectType: null,
                    project.OutputRefFilePath)
                .WithAnalyzerConfigDocuments(Files(id, project.AnalyzerConfigDocuments))
                .WithDefaultNamespace(project.DefaultNamespace)
                .WithCompilationOutputInfo(default(CompilationOutputInfo)
                    .WithAssemblyPath(project.AssemblyPath)
                    .WithGeneratedFilesOutputDirectory(project.GeneratedFilesDirectory));
        }

        AnalyzerReference Analyzer(string file) =>
            analyzers.TryGetValue(file, out var known) ? known : analyzers[file] = new AnalyzerFileReference(file, loader);

        // All projects share what was read from an assembly.
        MetadataReference Assembly(SavedReference reference)
        {
            if (!assemblies.TryGetValue(reference.Target, out var assembly))
            {
                var comments = Path.ChangeExtension(reference.Target, ".xml");
                assemblies[reference.Target] = assembly = MetadataReference.CreateFromFile(
                    reference.Target, documentation: File.Exists(comments) ? XmlDocumentationProvider.CreateFromFile(comments) : null);
            }

            return assembly.WithProperties(new MetadataReferenceProperties(MetadataImageKind.Assembly, [.. reference.Aliases], reference.EmbedTypes));
        }
    }

    private static SavedProject? Of(Project project)
    {
        if (project.FilePath is null || SavedOptions.Of(project) is not { } options
            || project.MetadataReferences.Any(r => r is not PortableExecutableReference { FilePath: not null })
            || project.AnalyzerReferences.Any(r => r.FullPath is null)
            || project.TextDocuments().Any(d => d.FilePath is null))
        {
            return null;
        }

        return new SavedProject(
            project.Id.Id,
            project.Name,
            project.AssemblyName,
            project.FilePath,
            project.OutputFilePath,
            project.OutputRefFilePath,
            project.CompilationOutputInfo.AssemblyPath,
            project.CompilationOutputInfo.GeneratedFilesOutputDirectory,
            project.DefaultNamespace,
            options,
            Files(project.Documents),
            Files(project.AdditionalDocuments),
            Files(project.AnalyzerConfigDocuments),
            [.. project.AllProjectReferences.Select(r => new SavedReference($"{r.ProjectId.Id}", Names(r.Aliases), r.EmbedInteropTypes))],
            [.. project.MetadataReferences.Cast<PortableExecutableReference>()
                .Select(r => new SavedReference(r.FilePath!, Names(r.Properties.Aliases), r.Properties.EmbedInteropTypes))],
            [.. project.AnalyzerReferences.Select(r => r.FullPath!)]);
    }

    private static List<string> Names(System.Collections.Immutable.ImmutableArray<string> aliases) => aliases.IsDefault ? [] : [.. aliases];

    private static List<SavedFile> Files(IEnumerable<TextDocument> documents) =>
        [.. documents.Select(d => new SavedFile(d.Name, d.Folders, d.FilePath!))];

    private static IEnumerable<DocumentInfo> Files(ProjectId project, IEnumerable<SavedFile> files) => files.Select(f =>
        DocumentInfo.Create(
            DocumentId.CreateNewId(project),
            f.Name,
            f.Folders,
            SourceCodeKind.Regular,
            new FileTextLoader(f.Path, Encoding.UTF8),
            f.Path));
}
