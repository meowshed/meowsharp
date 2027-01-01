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

    private static readonly SymbolDisplayFormat WithTypeParameters = WithoutParameters.WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters);

    /// <summary>The type or member with a name such as `Order`, `Order.Submit`, or `Order.Submit(string)`.</summary>
    /// <exception cref="ArgumentException">Nothing or several things match. The message lists what does exist.</exception>
    public async Task<ISymbol> FindAsync(string name)
    {
        // The name of a type alone means the type, and Order.Order its constructor.
        var isConstructor = PartsOf(name) is [.., var last, var again] && last == again;
        var named = (await NamedAsync(name).ConfigureAwait(false))
            .ToLookup(s => s is IMethodSymbol { MethodKind: MethodKind.Constructor });

        // A type can also be in a namespace of the same name.
        var found = named[isConstructor && named[true].Any()].ToList();
        if (found.Count == 0)
        {
            // Roslyn has names of its own for operators, indexers, and explicit implementations.
            found = [.. (await MembersAsync().ConfigureAwait(false)).Where(s => Listed(s) == name)];
        }

        // A name as this class lists it means only that, such as Result, next to Result<T>. And Session is the type,
        // although Request.Session ends in the same name.
        if (found.Where(s => Listed(s) == name).ToList() is [var listed])
        {
            return listed;
        }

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

        var all = (await DeclarationsAsync(solution.Projects, null).ConfigureAwait(false)).Where(s => s is not INamespaceSymbol).ToList();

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
        old = old.WithLineEndings();
        var places = parts.Sum(p => Code(p).Split(old).Length - 1);
        if (old.Length == 0 || places != 1)
        {
            throw new ArgumentException($"The old text is {places} times in {name}, not once. SourceAsync(\"{name}\") shows the code.");
        }

        var part = parts.First(p => Code(p).Contains(old, StringComparison.Ordinal));
        return WithCode(part, Code(part).Replace(old, @new.WithLineEndings(), StringComparison.Ordinal));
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

        if (part.IsShared)
        {
            throw new ArgumentException($"{name} is declared together with others. Change the declaration with ReplaceAsync.");
        }

        // The blank lines around the declaration stay, except when nothing is left between them.
        var old = Code(part);
        var before = old[..(old.Length - old.TrimStart('\n').Length)];
        code = code.WithLineEndings().Trim('\n');
        return WithCode(part, code.Length == 0 ? "" : $"{before}{code}{(old.EndsWith('\n') ? "\n" : "")}");
    }

    /// <summary>The solution with a new file, in every project whose directory it is in.</summary>
    /// <exception cref="ArgumentException">The file exists, or no project is above it.</exception>
    public Solution AddFile(string file, string text)
    {
        var path = Path.GetFullPath(file, root);
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"{file} isn't a C# file. Write it with File.WriteAllText.");
        }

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

    /// <summary>The name as the lists in the messages show it.</summary>
    private static string Listed(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);

    private static string ShortName(ISymbol symbol) => symbol.ToDisplayString(WithoutNamespace);

    private static string SimpleName(string name)
    {
        return PartsOf(name)[^1];
    }

    private static bool IsNamed(ISymbol symbol, string name)
    {
        var full = symbol.ToDisplayString(
            name.Contains('(', StringComparison.Ordinal) ? SymbolDisplayFormat.CSharpErrorMessageFormat
            : name.Contains('<', StringComparison.Ordinal) ? WithTypeParameters
            : WithoutParameters);
        return full == name || full.EndsWith($".{name}", StringComparison.Ordinal) || Listed(symbol) == name;
    }

    /// <summary>The parts of a name without type parameters and parameters.</summary>
    private static string[] PartsOf(string name)
    {
        var plain = new System.Text.StringBuilder();
        var depth = 0;
        foreach (var c in name.Split('(')[0])
        {
            depth += c == '<' ? 1 : 0;
            plain.Append(depth == 0 ? $"{c}" : "");
            depth -= c == '>' ? 1 : 0;
        }

        return plain.ToString().Split('.');
    }

    private static string Code(Part part) => part.Text.ToString(part.Span).WithLineEndings();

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

    /// <summary>Everything with the name. Only the projects that declare it are compiled, with what they depend on.</summary>
    private async Task<List<ISymbol>> NamedAsync(string name)
    {
        var path = PartsOf(name);
        var declares = await Task.WhenAll(solution.Projects.Select(p => Task.Run(() => DeclaresAsync(p, path), cancellationToken))).ConfigureAwait(false);
        var found = await FindIn(solution.Projects.Where((_, i) => declares[i])).ConfigureAwait(false);

        // What a source generator writes isn't in the documents.
        return found.Count > 0 ? found : await FindIn(solution.Projects).ConfigureAwait(false);

        async Task<List<ISymbol>> FindIn(IEnumerable<Project> projects) =>
            [.. (await DeclarationsAsync(projects, path[^1]).ConfigureAwait(false)).Where(s => IsNamed(s, name))];
    }

    /// <summary>Whether the syntax of a project may declare the last name inside all the others.</summary>
    private async Task<bool> DeclaresAsync(Project project, string[] path)
    {
        foreach (var document in project.Documents)
        {
            var text = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
            if (path.All(n => text.Contains(n, StringComparison.Ordinal))
                && await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is { } syntax
                && syntax.DescendantTokens().Any(t => t.ValueText == path[^1] && t.Parent is not SimpleNameSyntax && path[..^1].All(Around(t).Contains)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The names of the types and namespaces that a token is in.</summary>
    private static HashSet<string> Around(SyntaxToken token) =>
    [
        .. token.Parent!.AncestorsAndSelf().SelectMany(n => n switch
        {
            BaseTypeDeclarationSyntax type => [type.Identifier.ValueText],
            BaseNamespaceDeclarationSyntax space => space.Name.DescendantTokens().Select(t => t.ValueText),
            _ => Enumerable.Empty<string>(),
        }),
    ];

    /// <summary>Every member, also those that Roslyn's search by name leaves out.</summary>
    private async Task<IEnumerable<ISymbol>> MembersAsync() =>
        (await DeclarationsAsync(solution.Projects, null).ConfigureAwait(false)).OfType<INamedTypeSymbol>()
            .SelectMany(t => t.GetMembers()).Where(m => !m.IsImplicitlyDeclared);

    /// <summary>What the source declares, each once however many target frameworks compile it.</summary>
    private async Task<IEnumerable<ISymbol>> DeclarationsAsync(IEnumerable<Project> projects, string? name)
    {
        var found = await Task.WhenAll(projects.Select(p => Task.Run(
            () => SymbolFinder.FindSourceDeclarationsAsync(p, n => name is null || n == name, SymbolFilter.TypeAndMember, cancellationToken),
            cancellationToken))).ConfigureAwait(false);
        var symbols = found.Zip(projects, (all, project) => all.Select(s => (Symbol: s, project.FilePath))).SelectMany(s => s).ToList();

        // A constructor has the name of its type for a reader, but not for Roslyn.
        symbols.AddRange(symbols.Where(s => s.Symbol is INamedTypeSymbol)
            .SelectMany(t => ((INamedTypeSymbol)t.Symbol).InstanceConstructors.Select(c => (Symbol: (ISymbol)c, t.FilePath)))
            .Where(c => !c.Symbol.IsImplicitlyDeclared).ToList());

        // A file can be in several projects. And a target framework can leave out a part of a type, so the most complete
        // one counts.
        return symbols
            .Where(s => s.Symbol.Locations.Any(l => l.IsInSource && !SourceFiles.IsBuildOutput(l.SourceTree.FilePath)))
            .GroupBy(s => (s.FilePath, s.Symbol.GetDocumentationCommentId() ?? Listed(s.Symbol)))
            .Select(g => g.MaxBy(s => s.Symbol.DeclaringSyntaxReferences.Length).Symbol)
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
            return [new Part(path, text, new TextSpan(0, text.Length), IsShared: false)];
        }

        var parts = new List<Part>();
        foreach (var reference in References(await FindAsync(name).ConfigureAwait(false)))
        {
            // Of a field, Roslyn gives only the name and the value.
            var syntax = await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
            var declaration = syntax is VariableDeclaratorSyntax ? syntax.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? syntax : syntax;
            var text = await reference.SyntaxTree.GetTextAsync(cancellationToken).ConfigureAwait(false);

            // A directive above a declaration is about more than the declaration.
            var start = declaration.GetLeadingTrivia().LastOrDefault(t => t.IsDirective) is { RawKind: not 0 } directive
                ? directive.FullSpan.End
                : declaration.FullSpan.Start;
            parts.Add(new Part(
                reference.SyntaxTree.FilePath, text, TextSpan.FromBounds(start, declaration.FullSpan.End),
                declaration is BaseFieldDeclarationSyntax { Declaration.Variables.Count: > 1 }));
        }

        return parts;
    }

    // A partial member has two symbols.
    private static IEnumerable<SyntaxReference> References(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Concat(symbol switch
    {
        IMethodSymbol m => (m.PartialImplementationPart ?? m.PartialDefinitionPart)?.DeclaringSyntaxReferences ?? [],
        IPropertySymbol p => (p.PartialImplementationPart ?? p.PartialDefinitionPart)?.DeclaringSyntaxReferences ?? [],
        _ => [],
    });

    private Solution WithCode(Part part, string code)
    {
        var text = SourceText.From(
            part.Text.ToString(TextSpan.FromBounds(0, part.Span.Start)) + code + part.Text.ToString(TextSpan.FromBounds(part.Span.End, part.Text.Length)),
            part.Text.Encoding);
        return solution.GetDocumentIdsWithFilePath(part.File).Aggregate(solution, (s, id) => s.WithText(id, text));
    }

    /// <summary>One place where something is declared.</summary>
    /// <param name="File">The full path.</param>
    /// <param name="Text">The text of the file.</param>
    /// <param name="Span">The declaration with its comments and attributes.</param>
    /// <param name="IsShared">Whether the declaration also declares something else.</param>
    private sealed record Part(string File, SourceText Text, TextSpan Span, bool IsShared);
}
