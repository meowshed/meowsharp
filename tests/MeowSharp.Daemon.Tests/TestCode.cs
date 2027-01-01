// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Changes;
using MeowSharp.Daemon.Scripting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Tests;

/// <summary>A directory with a project, as files and as a solution, without MSBuild.</summary>
internal sealed class TestCode : IDisposable
{
    private readonly AdhocWorkspace _workspace = new();

    public TestCode(params (string File, string Text)[] files)
        : this(["App"], files)
    {
    }

    /// <summary>Several projects with one project file stand for its target frameworks.</summary>
    public TestCode(string[] projects, params (string File, string Text)[] files)
    {
        // The path as the system gives it back: on macOS, the temporary directory is a link.
        Root = Directory.CreateTempSubdirectory("meowsharp-").FullName;
        var file = Write("App.csproj", "<Project />");
        foreach (var (name, text) in files)
        {
            Write(name, text);
        }

        var solution = _workspace.CurrentSolution;
        foreach (var project in projects)
        {
            var id = ProjectId.CreateNewId();
            solution = solution.AddProject(ProjectInfo.Create(
                id, VersionStamp.Default, project, "App", LanguageNames.CSharp, file,
                compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
                metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]));
            foreach (var (name, text) in files)
            {
                solution = solution.AddDocument(DocumentId.CreateNewId(id), Path.GetFileName(name), SourceText.From(text), filePath: PathOf(name));
            }
        }

        Solution = SnapshotMarker.Mark(solution);
    }

    public string Root { get; }

    public Solution Solution { get; }

    public Document Document(string file) => Solution.GetDocument(Solution.GetDocumentIdsWithFilePath(PathOf(file))[0])!;

    public NamedCode Named() => new(Solution, Root, TestContext.Current.CancellationToken);

    public Task<ChangeReport> WriteAsync(Solution changed) => SolutionEdits.WriteAsync(Root, changed, TestContext.Current.CancellationToken);

    public string PathOf(string file) => Path.Combine(Root, file);

    public string Read(string file) => File.ReadAllText(PathOf(file));

    public string Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
        File.WriteAllText(PathOf(file), text);
        return PathOf(file);
    }

    /// <summary>The files there are, in the order of their names.</summary>
    public string[] Files() =>
        [.. Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    public void Dispose()
    {
        _workspace.Dispose();
        foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.LinkTarget is null))
        {
            file.IsReadOnly = false;
        }

        Directory.Delete(Root, recursive: true);
    }
}
