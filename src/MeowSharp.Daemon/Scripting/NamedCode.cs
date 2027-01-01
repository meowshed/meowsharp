// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Finds, shows, and changes code by its name.</summary>
/// <param name="solution">The solution to look in.</param>
/// <param name="root">The directory that paths of files are relative to.</param>
/// <param name="cancellationToken">Stops the search.</param>
internal sealed class NamedCode(Solution solution, string root, CancellationToken cancellationToken)
{
    private static readonly SymbolDisplayFormat WithoutNamespace = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

    private static readonly SymbolDisplayFormat WithoutParameters = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

    /// <summary>The type or member with a name such as `Order`, `Order.Submit`, or `Order.Submit(string)`.</summary>
    /// <exception cref="ArgumentException">Nothing or several things match. The message lists what does exist.</exception>
    public async Task<ISymbol> FindAsync(string name)
    {
        // The name of a type alone means the type, and Order.Order its constructor.
        var isConstructor = name.Split('(')[0].Split('.') is [.., var last, var again] && last == again;
        var named = (await DeclarationsAsync(SimpleName(name)).ConfigureAwait(false)).Where(s => IsNamed(s, name))
            .ToLookup(s => s is IMethodSymbol { MethodKind: MethodKind.Constructor });

        // A type can also be in a namespace of the same name.
        var found = named[isConstructor && named[true].Any()].ToList();

        // Session is the type, although Request.Session ends in the same name.
        if (found.Where(s => ShortName(s) == name).ToList() is [var exact])
        {
            return exact;
        }

        if (found.Count == 1)
        {
            return found[0];
        }

        if (found.Count > 1)
        {
            throw new ArgumentException($"{name} is ambiguous. Use one of these names:{List(found)}");
        }

        var all = (await DeclarationsAsync(null).ConfigureAwait(false)).Where(s => s is not INamespaceSymbol).ToList();

        // When the type is right and the member isn't, only the members of the type help.
        var type = name.LastIndexOf('.') is > 0 and var dot
            ? all.FirstOrDefault(s => s is INamedTypeSymbol && IsNamed(s, name[..dot]))
            : null;
        var near = type is null ? all : all.Where(s => SymbolEqualityComparer.Default.Equals(s.ContainingType, type));
        throw new ArgumentException(
            $"Nothing is named {name}. The most similar names:{List(near.MostSimilar(SimpleName(name), s => s.Name))}");
    }

    /// <summary>The declaration of a name, or a file, under a comment with its place.</summary>
    public async Task<string> SourceAsync(string name)
    {
        var parts = (await FindPartsAsync(name).ConfigureAwait(false)).ToLookup(p => IsGenerated(p.File));
        var shown = parts[parts[false].Any() ? false : true].Select(p =>
            $"// {Path.GetRelativePath(root, p.File)}:{p.Text.Lines.GetLinePosition(FirstVisible(p)).Line + 1}\n{Code(p).Trim('\n')}");
        var rest = parts[false].Any() && parts[true].Any()
            ? [$"// Generated parts aren't shown: {string.Join(", ", parts[true].Select(p => Path.GetFileName(p.File)).Distinct())}"]
            : Array.Empty<string>();
        return string.Join("\n\n", shown.Concat(rest));
    }

    /// <summary>The solution with a text replaced inside the declaration of a name, or inside a file.</summary>
    /// <exception cref="ArgumentException">The old text isn't there exactly once.</exception>
    public async Task<Solution> ReplaceAsync(string name, string old, string @new)
    {
        var parts = await FindPartsAsync(name).ConfigureAwait(false);
        old = old.ReplaceLineEndings("\n");
        var places = parts.Sum(p => Code(p).Split(old).Length - 1);
        if (old.Length == 0 || places != 1)
        {
            throw new ArgumentException($"The old text is {places} times in {name}, not once. SourceAsync(\"{name}\") shows the code.");
        }

        var part = parts.First(p => Code(p).Contains(old, StringComparison.Ordinal));
        return WithCode(part, Code(part).Replace(old, @new.ReplaceLineEndings("\n"), StringComparison.Ordinal));
    }

    /// <summary>The solution with the whole declaration of a name replaced, with its comments and attributes.</summary>
    /// <exception cref="ArgumentException">The declaration has several parts.</exception>
    public async Task<Solution> RewriteAsync(string name, string code)
    {
        var parts = await FindPartsAsync(name).ConfigureAwait(false);
        if (parts is not [var part])
        {
            throw new ArgumentException($"{name} is declared in {parts.Count} places. Change its files one by one.");
        }

        // The blank lines around the declaration stay, except when nothing is left between them.
        var old = Code(part);
        var before = old[..(old.Length - old.TrimStart('\n').Length)];
        code = code.ReplaceLineEndings("\n").Trim('\n');
        return WithCode(part, code.Length == 0 ? "" : $"{before}{code}{(old.EndsWith('\n') ? "\n" : "")}");
    }

    /// <summary>The solution with a new file, in every project whose directory it is in.</summary>
    /// <exception cref="ArgumentException">The file exists, or no project is above it.</exception>
    public Solution AddFile(string file, string text)
    {
        var path = Path.GetFullPath(file, root);
        if (File.Exists(path) || solution.GetDocumentIdsWithFilePath(path).Length > 0)
        {
            throw new ArgumentException($"{file} already exists.");
        }

        var owner = solution.Projects
            .Where(p => Path.GetDirectoryName(p.FilePath) is { } home && path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .MaxBy(p => p.FilePath!.LastIndexOf(Path.DirectorySeparatorChar))
            ?? throw new ArgumentException($"{file} isn't in the directory of a project.");
        var folders = Path.GetRelativePath(Path.GetDirectoryName(owner.FilePath)!, path).Split(Path.DirectorySeparatorChar)[..^1];
        return solution.Projects.Where(p => p.FilePath == owner.FilePath).Aggregate(
            solution,
            (s, p) => s.AddDocument(DocumentId.CreateNewId(p.Id), Path.GetFileName(path), SourceText.From(text), folders, path));
    }

    // What a source generator writes has no document with its path in the solution.
    private bool IsGenerated(string file) =>
        solution.GetDocumentIdsWithFilePath(file).IsEmpty || SourceFiles.IsBuildOutput(file)
        || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);

    private static string ShortName(ISymbol symbol) => symbol.ToDisplayString(WithoutNamespace);

    private static string SimpleName(string name)
    {
        var plain = name.Split('(')[0];
        return plain[(plain.LastIndexOf('.') + 1)..];
    }

    private static bool IsNamed(ISymbol symbol, string name)
    {
        var full = symbol.ToDisplayString(name.Contains('(', StringComparison.Ordinal) ? SymbolDisplayFormat.CSharpErrorMessageFormat : WithoutParameters);
        if (full == name || full.EndsWith($".{name}", StringComparison.Ordinal))
        {
            return true;
        }

        // The parameters without their namespaces, as this class lists them.
        return symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat) == name;
    }

    private static string Code(Part part) => part.Text.ToString(part.Span).ReplaceLineEndings("\n");

    private static int FirstVisible(Part part)
    {
        var code = part.Text.ToString(part.Span);
        return part.Span.Start + code.Length - code.TrimStart('\r', '\n').Length;
    }

    private string List(IEnumerable<ISymbol> symbols)
    {
        var writer = new ResultWriter(root);
        return string.Concat(symbols.Select(s => $"\n  {writer.Describe(s)}"));
    }

    /// <summary>What the source declares, each once however many target frameworks compile it.</summary>
    private async Task<IEnumerable<ISymbol>> DeclarationsAsync(string? name)
    {
        var symbols = new List<ISymbol>();
        foreach (var project in solution.Projects)
        {
            symbols.AddRange(await SymbolFinder.FindSourceDeclarationsAsync(
                project, n => name is null || n == name, SymbolFilter.TypeAndMember, cancellationToken).ConfigureAwait(false));
        }

        // A constructor has the name of its type for a reader, but not for Roslyn.
        symbols.AddRange(symbols.OfType<INamedTypeSymbol>().SelectMany(t => t.InstanceConstructors).Where(c => !c.IsImplicitlyDeclared).ToList());
        return symbols
            .Where(s => s.Locations.Any(l => l.IsInSource && !SourceFiles.IsBuildOutput(l.SourceTree.FilePath)))
            .DistinctBy(s => (s.Locations[0].SourceTree?.FilePath, s.Locations[0].SourceSpan, s.Kind));
    }

    private async Task<List<Part>> FindPartsAsync(string name)
    {
        if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var path = Path.GetFullPath(name, root);
            var document = solution.GetDocument(solution.GetDocumentIdsWithFilePath(path).FirstOrDefault())
                ?? throw new ArgumentException($"No project has the file {name}. The most similar ones:" + string.Concat(solution.ByFile().Keys
                    .Select(f => Path.GetRelativePath(root, f)).MostSimilar(name, f => f).Select(f => $"\n  {f}")));
            var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
            return [new Part(path, text, new TextSpan(0, text.Length))];
        }

        var parts = new List<Part>();
        foreach (var reference in (await FindAsync(name).ConfigureAwait(false)).DeclaringSyntaxReferences)
        {
            // Of a field, Roslyn gives only the name and the value.
            var syntax = await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
            var declaration = syntax is VariableDeclaratorSyntax ? syntax.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? syntax : syntax;
            var text = await reference.SyntaxTree.GetTextAsync(cancellationToken).ConfigureAwait(false);
            parts.Add(new Part(reference.SyntaxTree.FilePath, text, declaration.FullSpan));
        }

        return parts;
    }

    private Solution WithCode(Part part, string code)
    {
        var text = SourceText.From(
            part.Text.ToString(TextSpan.FromBounds(0, part.Span.Start)) + code + part.Text.ToString(TextSpan.FromBounds(part.Span.End, part.Text.Length)),
            part.Text.Encoding);
        return solution.GetDocumentIdsWithFilePath(part.File).Aggregate(solution, (s, id) => s.WithText(id, text));
    }

    /// <summary>One place where something is declared.</summary>
    private sealed record Part(string File, SourceText Text, TextSpan Span);
}
