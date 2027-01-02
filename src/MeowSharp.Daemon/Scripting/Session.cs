// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Runtime.Loader;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>The memory of a REPL: each input can use what the earlier ones declared.</summary>
/// <remarks>
/// Every input is compiled as the continuation of the one before and loaded into one collectible context, so closing
/// the session frees all of it. One input runs at a time.
/// </remarks>
internal sealed class Session(string root, TimeProvider time) : IDisposable
{
    private const int MaxAnswer = 30_000;

    // How much of a note is repeated after its full text.
    private const int MaxRepeated = 120;

    // How long a cancelled script gets to end. Code outside the script may not look at the token.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    private static readonly CSharpParseOptions ParseOptions =
        new(LanguageVersion.Latest, kind: SourceCodeKind.Script);

    private static readonly CSharpCompilationOptions Options = new(
        OutputKind.DynamicallyLinkedLibrary,
        // Optimized code loses the line where an exception was thrown.
        optimizationLevel: OptimizationLevel.Debug,
        usings:
        [
            "System", "System.Collections.Generic", "System.Collections.Immutable", "System.IO", "System.Linq",
            "System.Text", "System.Text.RegularExpressions", "System.Threading", "System.Threading.Tasks",
            "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp", "Microsoft.CodeAnalysis.CSharp.Syntax",
            "Microsoft.CodeAnalysis.Diagnostics", "Microsoft.CodeAnalysis.Editing", "Microsoft.CodeAnalysis.FindSymbols",
            "Microsoft.CodeAnalysis.FlowAnalysis", "Microsoft.CodeAnalysis.Formatting", "Microsoft.CodeAnalysis.Operations",
            "Microsoft.CodeAnalysis.Rename", "Microsoft.CodeAnalysis.Simplification", "Microsoft.CodeAnalysis.Text",
            "MeowSharp.Daemon.References",
        ]);

    private static readonly Lazy<PortableExecutableReference[]> Assemblies = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(File.Exists)
            .Select(f => MetadataReference.CreateFromFile(f))]);

    // Roslyn keeps the symbols of an assembly with its reference, for any compilation that fits. An input has to get
    // those of the inputs before it, so sessions share the content of the files and not the symbols.
    private readonly MetadataReference[] _references =
        [.. Assemblies.Value.Select(a => ((AssemblyMetadata)a.GetMetadata()).GetReference(filePath: a.FilePath, display: a.FilePath))];

    private readonly SemaphoreSlim _gate = new(1);
    private readonly AssemblyLoadContext _context = new("session", isCollectible: true);
    private readonly string _id = $"s{Guid.NewGuid():N}";
    private readonly ScriptGlobals _globals = new() { Root = root };
    private readonly OldValues _values = new();

    // Ends what the inputs started and left behind.
    private readonly CancellationTokenSource _closed = new();

    // Notes about the load that this session has shown in full.
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);
    private CSharpCompilation? _last;
    private object?[] _state = [];
    private int _inputs;

    /// <summary>When the session was last used.</summary>
    public DateTimeOffset LastUsed { get; private set; } = time.GetUtcNow();

    /// <summary>Whether an input is running.</summary>
    public bool IsBusy => _gate.CurrentCount == 0;

    /// <summary>Whether a script didn't end when it was told to. Such a session can't be used any more.</summary>
    public bool IsStuck { get; private set; }

    /// <summary>Keeps the session from being closed as idle.</summary>
    public void Touch() => LastUsed = time.GetUtcNow();

    /// <summary>Runs an input after those before it.</summary>
    /// <param name="code">The code.</param>
    /// <param name="refresh">Brings the solution up to date with the disk.</param>
    /// <param name="timeout">How long it may run, with all that it starts.</param>
    /// <param name="cancellationToken">Is cancelled when nobody waits for the answer any more.</param>
    /// <returns>The answer, or null when the session ended before the input could start.</returns>
    public async Task<RunResponse?> RunAsync(
        string code, Func<CancellationToken, Task<SolutionSnapshot>> refresh, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Touch();
            if (IsStuck || _closed.IsCancellationRequested)
            {
                return null;
            }

            // The input before this one may have changed files.
            var snapshot = await refresh(cancellationToken).ConfigureAwait(false);
            return await RunInputAsync(code, snapshot, refresh, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // An idle session must not keep old code alive. Its variables can.
            _globals.End();
            Touch();
            _gate.Release();
        }
    }

    /// <summary>Ends the code that still runs, and lets the memory go once nothing does.</summary>
    public void Dispose()
    {
        _closed.Cancel();
        _context.Unload();
    }

    private async Task<RunResponse> RunInputAsync(
        string code, SolutionSnapshot snapshot, Func<CancellationToken, Task<SolutionSnapshot>> refresh, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions, $"input {_inputs + 1}", System.Text.Encoding.UTF8, cancellationToken);
        tree = AwaitRewriter.Rewrite(tree, cancellationToken);
        var compilation = CSharpCompilation.CreateScriptCompilation(
            $"{_id}_{++_inputs}", tree, _references, Options, _last, typeof(object), typeof(ScriptGlobals));
        var model = compilation.GetSemanticModel(tree);
        if (CompileErrors.Describe(model, compilation.GetDiagnostics(cancellationToken)) is { } errors)
        {
            return new RunResponse(RunOutcome.CompileError, errors, []);
        }

        var (old, set) = _values.Follow(model, snapshot.Version);
        var notes = Notes(old, snapshot);
        var root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        var guarded = compilation.ReplaceSyntaxTree(
            tree, tree.WithRootAndOptions(new GuardRewriter(model).Visit(root)!, ParseOptions));
        var entry = Load(guarded, cancellationToken);
        var hasValue = HasValue(root, model);

        // It isn't disposed, because the time is also up for tasks that outlive the input.
        var time = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        time.CancelAfter(timeout);
        using var leaving = cancellationToken.UnsafeRegister(static source => ((CancellationTokenSource)source!).Cancel(), time);
        _globals.Begin(snapshot, refresh, time.Token);

        object?[] state = _state is [] ? [_globals, null] : [.. _state, null];
        var answer = new AnswerText(MaxAnswer);
        var run = Task.Run(() => ScriptGuard.RunAsync(() => ExecuteAsync(entry, state, hasValue, answer), time.Token), CancellationToken.None);
        var outcome = RunOutcome.Completed;
        if (!await EndsAsync(run, time.Token).ConfigureAwait(false))
        {
            IsStuck = true;
            cancellationToken.ThrowIfCancellationRequested();
            outcome = RunOutcome.TimedOut;
            await answer.WriteLineAsync("The code didn't stop when its time was up and still runs. The session is lost.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }
        else if (!run.IsCompletedSuccessfully)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isTimeUp = time.IsCancellationRequested && (run.IsCanceled || IsCancellation(run.Exception!));
            outcome = isTimeUp ? RunOutcome.TimedOut : RunOutcome.Exception;
            var reason = isTimeUp ? $"Stopped after {timeout.TotalSeconds} seconds."
                : $"{Describe(run.Exception?.InnerException ?? new OperationCanceledException())}\n";
            await answer.WriteLineAsync($"{reason}{(isTimeUp ? " " : "")}Nothing from this input is remembered.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            _state = state;
            _last = guarded;
            _values.Remember(guarded.ScriptClass!, set, _globals.Version);
        }

        notes.AddRange(_globals.TakeNotes());
        if (answer.Total > MaxAnswer)
        {
            notes.Add($"The output was cut: {MaxAnswer} of {answer.Total} characters are shown. Select less, or count first.");
        }

        return new RunResponse(outcome, answer.ToString(), notes);
    }

    /// <summary>Waits until a run ends, or was told to end and didn't.</summary>
    private static async Task<bool> EndsAsync(Task run, CancellationToken cancellationToken)
    {
        await run.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await run.WaitAsync(Grace, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return run.IsCompleted;
    }

    // Code that waits for several tasks at once gets the cancellation of each.
    private static bool IsCancellation(AggregateException exception) =>
        exception.Flatten().InnerExceptions.All(e => e is OperationCanceledException);

    private async Task<bool> ExecuteAsync(MethodInfo entry, object?[] state, bool hasValue, AnswerText answer)
    {
        ConsoleCapture.Redirect(answer);
        var result = await entry.CreateDelegate<Func<object?[], Task<object?>>>()(state).ConfigureAwait(false);

        // A lazy result runs code of the script, so it is written under the same guard.
        if (hasValue)
        {
            new ResultWriter(_globals.Root).Write(result, answer);
        }
        else if (answer.Total == 0)
        {
            await answer.WriteLineAsync("(done, no value)").ConfigureAwait(false);
        }

        return true;
    }

    private MethodInfo Load(CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.Emit(assembly, symbols, cancellationToken: cancellationToken);
        if (!emitted.Success)
        {
            var error = emitted.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
            throw new InvalidOperationException($"MeowSharp's guard broke the script, which is a bug of MeowSharp: {error}");
        }

        assembly.Position = 0;
        symbols.Position = 0;
        var entry = compilation.GetEntryPoint(cancellationToken)!;
        return _context.LoadFromStream(assembly, symbols)
            .GetType(entry.ContainingType.MetadataName)!
            .GetMethod(entry.MetadataName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    }

    // Only an expression at the end without a semicolon has a value, unless it is a call that returns nothing.
    private static bool HasValue(SyntaxNode root, SemanticModel model) =>
        root is CompilationUnitSyntax { Members: [.., GlobalStatementSyntax { Statement: ExpressionStatementSyntax { SemicolonToken.IsMissing: true } last }] }
        && model.GetTypeInfo(last.Expression).Type is not { SpecialType: SpecialType.System_Void };

    private List<string> Notes(IReadOnlyList<string> old, SolutionSnapshot snapshot)
    {
        List<string> notes = [.. snapshot.Problems.Where(p => !_told.Contains(p)).Select(p => $"INCOMPLETE: {p}")];
        if (snapshot.Problems.Where(_told.Contains).ToList() is [var first, .. var others])
        {
            var more = others.Count == 0 ? "" : $" And {others.Count} more problem(s).";
            notes.Add($"INCOMPLETE, as said in full before: {Shorten(first)}{more}");
        }

        if (snapshot.NotBuiltNote is { } notBuilt && _told.Add(notBuilt))
        {
            notes.Add(notBuilt);
        }

        _told.UnionWith(snapshot.Problems);
        if (old.Count > 0)
        {
            notes.Add($"OLD CODE: the code has changed since {string.Join(", ", old)} got a value. Compute it again if it describes the code.");
        }

        return notes;
    }

    private static string Shorten(string text) => text.Length <= MaxRepeated ? text : $"{text[..MaxRepeated]}...";

    private static string Describe(Exception exception)
    {
        var cause = exception is AggregateException { InnerExceptions: [var only] } ? only : exception;
        var frame = new System.Diagnostics.StackTrace(cause, fNeedFileInfo: true).GetFrames()
            .FirstOrDefault(f => f.GetFileName()?.StartsWith("input ", StringComparison.Ordinal) == true);
        var place = frame is null ? "" : $" at line {frame.GetFileLineNumber()} of {frame.GetFileName()}";
        return $"{cause.GetType().Name}{place}: {cause.Message}";
    }
}
