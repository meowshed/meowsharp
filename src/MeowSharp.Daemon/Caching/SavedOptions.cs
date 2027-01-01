// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MeowSharp.Daemon.Caching;

/// <summary>The settings of a C# project in a form that can be stored.</summary>
internal sealed record SavedOptions(
    OutputKind OutputKind,
    string? ModuleName,
    string? MainTypeName,
    IReadOnlyList<string> Usings,
    OptimizationLevel OptimizationLevel,
    bool CheckOverflow,
    bool AllowUnsafe,
    string? CryptoKeyContainer,
    string? CryptoKeyFile,
    byte[] CryptoPublicKey,
    bool? DelaySign,
    Platform Platform,
    ReportDiagnostic GeneralDiagnosticOption,
    int WarningLevel,
    IReadOnlyDictionary<string, ReportDiagnostic> SpecificDiagnosticOptions,
    bool ConcurrentBuild,
    bool Deterministic,
    bool PublicSign,
    bool ReportSuppressedDiagnostics,
    MetadataImportOptions MetadataImportOptions,
    NullableContextOptions NullableContextOptions,
    LanguageVersion LanguageVersion,
    DocumentationMode DocumentationMode,
    SourceCodeKind Kind,
    IReadOnlyList<string> Symbols,
    IReadOnlyDictionary<string, string> Features)
{
    /// <summary>The settings of a project, or null when they have something that this doesn't keep.</summary>
    public static SavedOptions? Of(Project project)
    {
        if (project.CompilationOptions is not CSharpCompilationOptions options || project.ParseOptions is not CSharpParseOptions parse)
        {
            return null;
        }

        var saved = new SavedOptions(
            options.OutputKind,
            options.ModuleName,
            options.MainTypeName,
            options.Usings,
            options.OptimizationLevel,
            options.CheckOverflow,
            options.AllowUnsafe,
            options.CryptoKeyContainer,
            options.CryptoKeyFile,
            [.. options.CryptoPublicKey],
            options.DelaySign,
            options.Platform,
            options.GeneralDiagnosticOption,
            options.WarningLevel,
            Sorted(options.SpecificDiagnosticOptions),
            options.ConcurrentBuild,
            options.Deterministic,
            options.PublicSign,
            options.ReportSuppressedDiagnostics,
            options.MetadataImportOptions,
            options.NullableContextOptions,
            parse.SpecifiedLanguageVersion,
            parse.DocumentationMode,
            parse.SpecifiedKind,
            [.. parse.PreprocessorSymbolNames],
            Sorted(parse.Features));

        // Roslyn can have settings that the list above doesn't know, such as experimental ones.
        return HaveSameValues(options, saved.ToCompilationOptions("")) && HaveSameValues(parse, saved.ToParseOptions()) ? saved : null;
    }

    /// <param name="directory">The project's directory, from which the compiler finds key files.</param>
    public CSharpCompilationOptions ToCompilationOptions(string directory) => new(
        OutputKind,
        ReportSuppressedDiagnostics,
        ModuleName,
        MainTypeName,
        scriptClassName: null,
        Usings,
        OptimizationLevel,
        CheckOverflow,
        AllowUnsafe,
        CryptoKeyContainer,
        CryptoKeyFile,
        [.. CryptoPublicKey],
        DelaySign,
        Platform,
        GeneralDiagnosticOption,
        WarningLevel,
        SpecificDiagnosticOptions,
        ConcurrentBuild,
        Deterministic,
        new XmlFileResolver(directory.Length > 0 ? directory : null),
        new SourceFileResolver([], directory.Length > 0 ? directory : null),
        metadataReferenceResolver: null,
        DesktopAssemblyIdentityComparer.Default,
        new DesktopStrongNameProvider(directory.Length > 0 ? [directory] : []),
        PublicSign,
        MetadataImportOptions,
        NullableContextOptions);

    public CSharpParseOptions ToParseOptions() =>
        new CSharpParseOptions(LanguageVersion, DocumentationMode, Kind, Symbols).WithFeatures(Features);

    // The order of a dictionary differs between processes, and the name of an entry in the cache must not.
    private static SortedDictionary<string, T> Sorted<T>(IEnumerable<KeyValuePair<string, T>> values) =>
        new(values.ToDictionary(), StringComparer.Ordinal);

    private static bool HaveSameValues(object one, object other) => one.GetType()
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .All(p => (p.GetValue(one), p.GetValue(other)) switch
        {
            (null, null) => true,
            (string or ValueType, _) and var (a, b) when a is not ImmutableArray<byte> and not ImmutableArray<string> and not ImmutableArray<Diagnostic> => Equals(a, b),
            (ImmutableArray<byte> a, ImmutableArray<byte> b) => a.SequenceEqual(b),
            (IEnumerable<string> a, IEnumerable<string> b) => a.SequenceEqual(b),
            (IReadOnlyDictionary<string, ReportDiagnostic> a, IReadOnlyDictionary<string, ReportDiagnostic> b) => a.Count == b.Count && !a.Except(b).Any(),
            (IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) => a.Count == b.Count && !a.Except(b).Any(),

            // The objects that find files are made anew, and the workspace sets the one for .editorconfig.
            _ => true,
        });
}
