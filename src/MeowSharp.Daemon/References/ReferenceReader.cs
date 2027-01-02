// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace MeowSharp.Daemon.References;

/// <summary>Reads what one project declares and refers to, also where the code doesn't name it.</summary>
internal static class ReferenceReader
{
    public static async Task<ProjectReferences> ReadAsync(Project project, CancellationToken cancellationToken)
    {
        var generated = await project.GetSourceGeneratedDocumentsAsync(cancellationToken).ConfigureAwait(false);
        var files = await Task.WhenAll(project.Documents.Concat(generated).Select(d => Task.Run(() => ReadAsync(d, cancellationToken), cancellationToken)))
            .ConfigureAwait(false);

        var names = new Table<SymbolName>();
        var paths = new Table<ProjectFile>();
        List<int> places = [], declared = [], bases = [], runs = [];
        foreach (var file in files)
        {
            var path = paths.Add(file.File);
            foreach (var (from, to, kind, line) in file.Places)
            {
                places.AddRange([names.Add(from), names.Add(to), (int)kind, path, line]);
            }

            foreach (var (name, line) in file.Declared)
            {
                declared.AddRange([names.Add(name), path, line]);
            }

            foreach (var (name, @base) in file.Bases)
            {
                bases.AddRange([names.Add(name), names.Add(@base)]);
            }

            foreach (var (name, other) in file.Runs)
            {
                runs.AddRange([names.Add(name), names.Add(other)]);
            }
        }

        return new ProjectReferences(names.Items, paths.Items, [.. places], [.. declared], [.. bases], [.. runs]) { Project = project.Name };
    }

    private static async Task<FileReferences> ReadAsync(Document document, CancellationToken cancellationToken)
    {
        var isGenerated = document is SourceGeneratedDocument || SourceFiles.IsBuildOutput(document.FilePath);
        var file = new FileReferences(new ProjectFile(document.FilePath ?? document.Name, isGenerated));
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model)
        {
            return file;
        }

        var root = await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        new Walk(model, file, cancellationToken).Visit(root);
        return file;
    }

    private sealed record FileReferences(ProjectFile File)
    {
        public HashSet<(SymbolName From, SymbolName To, ReferenceKind Kind, int Line)> Places { get; } = [];

        public List<(SymbolName Name, int Line)> Declared { get; } = [];

        public HashSet<(SymbolName Name, SymbolName Base)> Bases { get; } = [];

        public HashSet<(SymbolName Name, SymbolName Other)> Runs { get; } = [];
    }

    private sealed class Table<T>
        where T : notnull
    {
        private readonly Dictionary<T, int> _positions = [];

        public List<T> Items { get; } = [];

        public int Add(T item)
        {
            if (!_positions.TryGetValue(item, out var position))
            {
                _positions[item] = position = Items.Count;
                Items.Add(item);
            }

            return position;
        }
    }

    private sealed class Walk(SemanticModel model, FileReferences file, CancellationToken cancellationToken)
        : CSharpSyntaxWalker(SyntaxWalkerDepth.StructuredTrivia)
    {
        private SymbolName _from = new("", "");

        public override void Visit(SyntaxNode? node)
        {
            if (node is null)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var outer = _from;
            if (node is MemberDeclarationSyntax and not (BaseNamespaceDeclarationSyntax or BaseFieldDeclarationSyntax or GlobalStatementSyntax)
                or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax }
                or CompilationUnitSyntax)
            {
                Declare(node);
            }

            // The arguments for the base class are code of the constructor, and the name of the class isn't.
            if (node is PrimaryConstructorBaseTypeSyntax { Parent.Parent: TypeDeclarationSyntax derived }
                && SymbolName.Of(PrimaryConstructorOf(model.GetDeclaredSymbol(derived, cancellationToken), derived)) is { } constructor)
            {
                _from = constructor;
            }
            else if (node is TypeSyntax { Parent: PrimaryConstructorBaseTypeSyntax { Parent.Parent: TypeDeclarationSyntax named } }
                && SymbolName.Of(model.GetDeclaredSymbol(named, cancellationToken)) is { } type)
            {
                _from = type;
            }

            Read(node);

            // The type of a field stands before its name.
            if (node is BaseFieldDeclarationSyntax field && SymbolName.Of(model.GetDeclaredSymbol(field.Declaration.Variables[0], cancellationToken)) is { } first)
            {
                _from = first;
            }

            base.Visit(node);
            _from = outer;
        }

        private void Declare(SyntaxNode node)
        {
            var symbol = model.GetDeclaredSymbol(node, cancellationToken);
            if (SymbolName.Of(symbol) is not { } name)
            {
                return;
            }

            _from = name;
            file.Declared.Add((name, LineOf(node is MemberDeclarationSyntax ? NameOf(node) : node.GetFirstToken())));
            switch (symbol)
            {
                case INamedTypeSymbol type:
                    DeclareType(name, type, node);
                    break;
                case IMethodSymbol { OverriddenMethod: { } method }:
                    Link(name, method);
                    break;
                case IPropertySymbol { OverriddenProperty: { } property }:
                    Link(name, property);
                    break;
                case IEventSymbol { OverriddenEvent: { } @event }:
                    Link(name, @event);
                    break;
            }
        }

        private void DeclareType(SymbolName name, INamedTypeSymbol type, SyntaxNode node)
        {
            foreach (var @base in type.Interfaces.Prepend(type.BaseType))
            {
                Link(name, @base);
            }

            // `class Order(int id)` declares a constructor too.
            if (SymbolName.Of(PrimaryConstructorOf(type, node)) is { } primary)
            {
                file.Declared.Add((primary, LineOf(NameOf(node))));
            }

            // So does each of its parameters declare a property in a record.
            if (node is RecordDeclarationSyntax { ParameterList: { } parameters })
            {
                foreach (var parameter in parameters.Parameters)
                {
                    var property = type.GetMembers(parameter.Identifier.ValueText).FirstOrDefault(m => m is IPropertySymbol && SyntaxOf(m) == parameter);
                    if (SymbolName.Of(property) is { } found)
                    {
                        file.Declared.Add((found, LineOf(parameter.Identifier)));
                    }
                }
            }

            if (type.DeclaringSyntaxReferences[0] is var first && first.SyntaxTree == model.SyntaxTree && first.Span == node.Span)
            {
                DeclareRuns(name, type);
            }

            // A base class can have the implementation of an interface that only this type names.
            if (type.TypeKind is TypeKind.Class or TypeKind.Struct)
            {
                foreach (var member in type.AllInterfaces.SelectMany(i => i.GetMembers()))
                {
                    if (type.FindImplementationForInterfaceMember(member) is { } implementation && SymbolName.Of(implementation) is { } found)
                    {
                        Link(found, member);
                    }
                }
            }
        }

        private void DeclareRuns(SymbolName name, INamedTypeSymbol type)
        {
            var members = type.GetMembers();
            var initialized = members.Where(m => m is not IFieldSymbol { IsConst: true } && SyntaxOf(m) is
                VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null }).ToLookup(m => m.IsStatic);
            foreach (var constructor in type.InstanceConstructors)
            {
                // The constructor with which a record copies itself runs no initializers.
                var written = SyntaxOf(constructor);
                var isCopy = type.IsRecord && constructor.IsImplicitlyDeclared && constructor.Parameters.Length == 1;
                if (isCopy || written is ConstructorDeclarationSyntax { Initializer.ThisOrBaseKeyword.RawKind: (int)SyntaxKind.ThisKeyword })
                {
                    continue;
                }

                foreach (var member in initialized[false])
                {
                    Run(constructor, member);
                }

                if (written is not (ConstructorDeclarationSyntax { Initializer: not null } or TypeDeclarationSyntax { BaseList.Types: [PrimaryConstructorBaseTypeSyntax, ..] })
                    && type.BaseType is { DeclaringSyntaxReferences.IsEmpty: false } @base)
                {
                    Run(constructor, @base.InstanceConstructors.Where(c => c.Parameters.All(p => p.IsOptional || p.IsParams)).MinBy(c => c.Parameters.Length));
                }
            }

            if (type.StaticConstructors.IsEmpty && !initialized[true].Any())
            {
                return;
            }

            // Roslyn has no symbol for one that the code doesn't write.
            var starter = new SymbolName(name.Assembly, $"M:{name.Id[2..]}.#cctor");
            foreach (var member in initialized[true])
            {
                if (SymbolName.Of(member) is { } holder)
                {
                    file.Runs.Add((starter, holder));
                }
            }

            foreach (var member in members.Where(m => m is IMethodSymbol { MethodKind: MethodKind.Constructor }
                or { IsStatic: true } and (IFieldSymbol { IsConst: false } or IPropertySymbol or IEventSymbol
                    or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion })))
            {
                if (SymbolName.Of(member) is { } user)
                {
                    file.Runs.Add((user, starter));
                }
            }
        }

        private void Run(ISymbol from, ISymbol? to)
        {
            if (SymbolName.Of(from) is { } name && SymbolName.Of(to) is { } other)
            {
                file.Runs.Add((name, other));
            }
        }

        private SyntaxNode? SyntaxOf(ISymbol symbol) => symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken);

        private IMethodSymbol? PrimaryConstructorOf(INamedTypeSymbol? type, SyntaxNode node) =>
            type?.InstanceConstructors.FirstOrDefault(c => !c.IsImplicitlyDeclared && SyntaxOf(c) == node);

        private void Link(SymbolName name, ISymbol? @base)
        {
            if (SymbolName.Of(@base) is { } other && other != name)
            {
                file.Bases.Add((name, other));
            }
        }

        private void Read(SyntaxNode node)
        {
            switch (node)
            {
                case SimpleNameSyntax { IsVar: false } name:
                    ReadName(name);
                    break;
                case BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax:
                case BinaryExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax:
                case CastExpressionSyntax or OrderingSyntax or SelectClauseSyntax or GroupClauseSyntax:
                    Add(node, model.GetSymbolInfo(node, cancellationToken), ReferenceKind.Call);
                    break;
                case ElementAccessExpressionSyntax or ElementBindingExpressionSyntax or ImplicitElementAccessSyntax:
                    var indexer = model.GetSymbolInfo(node, cancellationToken);
                    Add(node, indexer, indexer.Symbol is IMethodSymbol ? ReferenceKind.Call : KindOfAccess((ExpressionSyntax)node));
                    if (node.DescendantNodes().Any(n => n is RangeExpressionSyntax or PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.IndexExpression })
                        || model.GetTypeInfo(ArgumentOf(node), cancellationToken).Type is { Name: "Index" or "Range" })
                    {
                        AddImplicitIndexer(node);
                    }

                    break;
                case CollectionExpressionSyntax collection:
                    AddCollection(collection);
                    break;
                case RecursivePatternSyntax { PositionalPatternClause: not null }:
                    Add(node, ReferenceKind.Call, (model.GetOperation(node, cancellationToken) as IRecursivePatternOperation)?.DeconstructSymbol);
                    break;
                case ListPatternSyntax when model.GetOperation(node, cancellationToken) is IListPatternOperation list:
                    Add(node, ReferenceKind.Read, list.LengthSymbol, list.IndexerSymbol);
                    break;
                case SlicePatternSyntax when model.GetOperation(node, cancellationToken) is ISlicePatternOperation slice:
                    Add(node, slice.SliceSymbol is IMethodSymbol ? ReferenceKind.Call : ReferenceKind.Read, slice.SliceSymbol);
                    break;
                case AssignmentExpressionSyntax assignment:
                    Add(node, model.GetSymbolInfo(node, cancellationToken), ReferenceKind.Call);
                    Add(node, model.GetDeconstructionInfo(assignment));
                    break;
                case CommonForEachStatementSyntax loop:
                    var steps = model.GetForEachStatementInfo(loop);
                    Add(loop, ReferenceKind.Call, steps.GetEnumeratorMethod, steps.MoveNextMethod, steps.DisposeMethod, steps.ElementConversion.MethodSymbol);
                    Add(loop, ReferenceKind.Read, steps.CurrentProperty);
                    if (loop is ForEachVariableStatementSyntax parts)
                    {
                        Add(loop, model.GetDeconstructionInfo(parts));
                    }

                    break;
                case AwaitExpressionSyntax wait:
                    var awaiter = model.GetAwaitExpressionInfo(wait);
                    Add(wait, ReferenceKind.Call, awaiter.GetAwaiterMethod, awaiter.GetResultMethod);
                    Add(wait, ReferenceKind.Read, awaiter.IsCompletedProperty);
                    break;
                case InitializerExpressionSyntax { RawKind: (int)SyntaxKind.CollectionInitializerExpression } items:
                    foreach (var item in items.Expressions)
                    {
                        Add(item, model.GetCollectionInitializerSymbolInfo(item, cancellationToken), ReferenceKind.Call);
                    }

                    break;
                case QueryClauseSyntax clause:
                    var query = model.GetQueryClauseInfo(clause, cancellationToken);
                    Add(clause, query.OperationInfo, ReferenceKind.Call);
                    Add(clause, query.CastInfo, ReferenceKind.Call);
                    break;
                case UsingStatementSyntax use:
                    AddDispose(use, use.Expression ?? use.Declaration?.Variables[0].Initializer?.Value, use.AwaitKeyword != default);
                    break;
                case LocalDeclarationStatementSyntax local when local.UsingKeyword != default:
                    AddDispose(local, local.Declaration.Variables[0].Initializer?.Value, local.AwaitKeyword != default);
                    break;
            }

            if (node is ExpressionSyntax expression && model.GetConversion(expression, cancellationToken) is { IsUserDefined: true } conversion)
            {
                Add(node, ReferenceKind.Call, conversion.MethodSymbol);
            }
        }

        private void ReadName(SimpleNameSyntax name)
        {
            var info = model.GetSymbolInfo(name, cancellationToken);
            foreach (var symbol in info.Symbol is { } only ? [only] : info.CandidateSymbols)
            {
                var kind = IsOnlyName(name) ? ReferenceKind.Name : symbol switch
                {
                    INamedTypeSymbol => ReferenceKind.Type,
                    IMethodSymbol { MethodKind: MethodKind.Constructor } => ReferenceKind.Call,
                    IMethodSymbol => WholeOf(name).Parent is InvocationExpressionSyntax call && call.Expression == WholeOf(name)
                        ? ReferenceKind.Call
                        : ReferenceKind.Value,
                    _ => KindOfAccess(WholeOf(name)),
                };
                Add(name, kind, symbol);

                // The name of an attribute means its constructor and its type.
                if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor })
                {
                    Add(name, ReferenceKind.Type, symbol.ContainingType);
                }
            }
        }

        private static ExpressionSyntax ArgumentOf(SyntaxNode access) => access switch
        {
            ElementAccessExpressionSyntax element => element.ArgumentList.Arguments[0].Expression,
            ElementBindingExpressionSyntax binding => binding.ArgumentList.Arguments[0].Expression,
            _ => ((ImplicitElementAccessSyntax)access).ArgumentList.Arguments[0].Expression,
        };

        // `items[^1]` and `items[1..]` also ask for the length when the type has no indexer for them.
        private void AddImplicitIndexer(SyntaxNode access)
        {
            if (model.GetOperation(access, cancellationToken) is IImplicitIndexerReferenceOperation found)
            {
                Add(access, ReferenceKind.Read, found.LengthSymbol);
                Add(access, found.IndexerSymbol is IMethodSymbol ? ReferenceKind.Call : KindOfAccess((ExpressionSyntax)access), found.IndexerSymbol);
            }
        }

        private void AddCollection(CollectionExpressionSyntax collection)
        {
            if (model.GetOperation(collection, cancellationToken) is not ICollectionExpressionOperation { Type: { } type } made)
            {
                return;
            }

            Add(collection, ReferenceKind.Call, made.ConstructMethod);

            // Roslyn doesn't tell which methods fill the collection and read a spread one. The same call in words does.
            var isFilled = made.ConstructMethod is { MethodKind: MethodKind.Constructor };
            foreach (var element in collection.Elements)
            {
                var item = (element as ExpressionElementSyntax)?.Expression;
                if (element is SpreadElementSyntax spread && model.GetTypeInfo(spread.Expression, cancellationToken).Type is { } source)
                {
                    var start = MethodOf(source, "GetEnumerator", spread);
                    Add(spread, ReferenceKind.Call, start);
                    var read = source is IArrayTypeSymbol array
                        ? array.ElementType
                        : (start?.ReturnType.GetMembers("Current").FirstOrDefault() as IPropertySymbol)?.Type;
                    item = read is null ? null : DefaultOf(read);
                }

                if (isFilled && item is not null)
                {
                    Add(element, ReferenceKind.Call, MethodOf(type, "Add", element, item));
                }
            }
        }

        private IMethodSymbol? MethodOf(ITypeSymbol type, string name, SyntaxNode place, params IEnumerable<ExpressionSyntax> arguments)
        {
            var call = SyntaxFactory.InvocationExpression(
                SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, DefaultOf(type), SyntaxFactory.IdentifierName(name)),
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments.Select(SyntaxFactory.Argument))));
            return model.GetSpeculativeSymbolInfo(place.SpanStart, call, SpeculativeBindingOption.BindAsExpression).Symbol as IMethodSymbol;
        }

        private static DefaultExpressionSyntax DefaultOf(ITypeSymbol type) =>
            SyntaxFactory.DefaultExpression(SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));

        private void AddDispose(SyntaxNode place, ExpressionSyntax? resource, bool isAsync)
        {
            if (resource is null || model.GetTypeInfo(resource, cancellationToken).Type is not { } type)
            {
                return;
            }

            var (face, method) = isAsync ? ("System.IAsyncDisposable", "DisposeAsync") : ("System.IDisposable", "Dispose");
            var contract = model.Compilation.GetTypeByMetadataName(face)?.GetMembers(method).FirstOrDefault();
            Add(
                place,
                ReferenceKind.Call,
                (contract is null ? null : type.TypeKind is TypeKind.Interface or TypeKind.TypeParameter ? contract : type.FindImplementationForInterfaceMember(contract))
                    ?? type.GetMembers(method).FirstOrDefault(m => m is IMethodSymbol { Parameters.IsEmpty: true }));
        }

        private void Add(SyntaxNode place, DeconstructionInfo info)
        {
            Add(place, ReferenceKind.Call, info.Method);
            foreach (var nested in info.Nested)
            {
                Add(place, nested);
            }
        }

        private void Add(SyntaxNode place, SymbolInfo info, ReferenceKind kind) => Add(place, kind, info.Symbol);

        private void Add(SyntaxNode place, ReferenceKind kind, params ReadOnlySpan<ISymbol?> symbols)
        {
            foreach (var symbol in symbols)
            {
                // The operators of numbers and texts are part of the language.
                if (symbol is not IMethodSymbol { MethodKind: MethodKind.BuiltinOperator } && SymbolName.Of(symbol) is { } to)
                {
                    file.Places.Add((_from, to, kind, LineOf(place.GetFirstToken(includeDocumentationComments: true))));
                }
            }
        }

        private int LineOf(SyntaxToken token) => model.SyntaxTree.GetLineSpan(token.Span, cancellationToken).StartLinePosition.Line + 1;

        private static SyntaxToken NameOf(SyntaxNode member) => member switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier,
            DelegateDeclarationSyntax @delegate => @delegate.Identifier,
            MethodDeclarationSyntax method => method.Identifier,
            ConstructorDeclarationSyntax constructor => constructor.Identifier,
            PropertyDeclarationSyntax property => property.Identifier,
            EventDeclarationSyntax @event => @event.Identifier,
            EnumMemberDeclarationSyntax value => value.Identifier,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            OperatorDeclarationSyntax @operator => @operator.OperatorToken,
            _ => member.GetFirstToken(),
        };

        // `b` in `a.b`, `a?.b`, and `a::b` stands for the whole.
        private static ExpressionSyntax WholeOf(SimpleNameSyntax name) => name.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == name => access,
            MemberBindingExpressionSyntax binding => binding,
            _ => name,
        };

        private static bool IsOnlyName(SimpleNameSyntax name) =>
            name.IsPartOfStructuredTrivia()
            || name.Ancestors().TakeWhile(a => a is ExpressionSyntax or ArgumentSyntax or ArgumentListSyntax)
                .Any(a => a is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } });

        private static ReferenceKind KindOfAccess(ExpressionSyntax expression) => expression.Parent switch
        {
            AssignmentExpressionSyntax assignment when assignment.Left == expression =>
                assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ? ReferenceKind.Write : ReferenceKind.ReadWrite,
            PostfixUnaryExpressionSyntax change when !change.IsKind(SyntaxKind.SuppressNullableWarningExpression) => ReferenceKind.ReadWrite,
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } => ReferenceKind.ReadWrite,
            ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword } => ReferenceKind.Write,
            ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword } or RefExpressionSyntax => ReferenceKind.ReadWrite,
            ArgumentSyntax { Parent: TupleExpressionSyntax { Parent: AssignmentExpressionSyntax pair } tuple } when pair.Left == tuple => ReferenceKind.Write,
            _ => ReferenceKind.Read,
        };
    }
}
