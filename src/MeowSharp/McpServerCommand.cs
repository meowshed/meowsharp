// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using MeowSharp.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MeowSharp;

/// <summary>The MCP server: one tool that hands C# to the daemon.</summary>
internal static class McpServerCommand
{
    public static async Task RunAsync()
    {
        // One object for all calls: it holds the session and the connection.
        await using var tool = new CSharpTool();
        var builder = Host.CreateEmptyApplicationBuilder(null);

        // Standard output belongs to the protocol.
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddMcpServer().WithStdioServerTransport().WithTools(tool);
        await builder.Build().RunAsync().ConfigureAwait(false);
    }
}

/// <summary>The tool. It keeps one connection open, so the daemon stays as long as the MCP client does.</summary>
[McpServerToolType]
internal sealed class CSharpTool : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _session = $"mcp-{Guid.NewGuid():N}";

    // The solutions in which an earlier call ran, so that the session had something to lose.
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private DaemonConnection? _daemon;

    // The last input, if it didn't compile. Nothing of it ran, so it can be corrected and sent again.
    private (string Code, string Path)? _failed;

    [McpServerTool(Name = "csharp", Destructive = true, ReadOnly = false, OpenWorld = false)]
    [Description("""
        Runs C# against a .NET solution that is loaded in Roslyn. Use it for
        - refactorings, single or bulk: rename, move, change a signature with its calls, migrate an API everywhere;
        - custom refactorings: write the one you need when no tool has it;
        - custom static analysis: who calls this, what implements it, what a change affects, any rule of the project;
        - the errors and warnings of a build, without a build.
        For a plain text search or a small edit, use your ordinary tools.

        It is a REPL: variables, functions, and types stay for the next call. End with an expression without a
        semicolon to see its value, or print with Console.WriteLine. A sequence prints one item per line. Symbols,
        syntax, locations, and diagnostics print with their file and line, and tuples print their items.

        Available: Solution (the code as it is on disk now), Root (its directory), Cancellation (pass it on), and all
        of Roslyn's public API with the usual namespaces imported.

        The errors and warnings a build reports, without a build, after an edit or for a changed solution:
          await DiagnosticsAsync()
          await DiagnosticsAsync(changedSolution)
          await DiagnosticsAsync(Solution.Projects.First(p => p.Name == "App"), DiagnosticSeverity.Info)

        FindAsync takes the name of a type or member: "Order", "Order.Submit", "Order.Submit(string)". SourceAsync shows the
        code of such a name, or of a file:
          await SourceAsync("Order.Submit")

        Who calls a method:
          var method = await FindAsync("OrderService.Submit");
          (await SymbolFinder.FindCallersAsync(method, Solution)).Select(c => (c.CallingSymbol, c.Locations.Count()))

        For questions about the whole solution, ReferencesAsync gives an index of who refers to what. It is fast after the
        first call, also after edits. Members that nothing refers to:
          var index = await ReferencesAsync();
          index.Declarations.Where(d => !d.IsGenerated && index.To(d.Name).Count == 0 && index.BasesOf(d.Name).Count == 0)

        Every method longer than 60 lines:
          var trees = await Task.WhenAll(Solution.Projects.SelectMany(p => p.Documents).Select(d => d.GetSyntaxRootAsync()));
          trees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(m => m.GetText().Lines.Count > 60).Select(m => (m.Identifier, m.GetLocation()))

        Change code: make a changed solution from Solution, look at it, and write it. Both answers have the diff and the
        errors and warnings that came and went. ApplyAsync writes all files or none, never over a file that changed in
        the meantime, and Solution then has the new code. File.WriteAllText has none of that.
          var changed = await Renamer.RenameSymbolAsync(Solution, method, new SymbolRenameOptions(), "Send");
          changed = await ReplaceAsync("Order.Total", "old text", "new text", changed);
          changed = await RewriteAsync("Order.Count", "    public int Count => _lines.Count;", changed);
          changed = AddFile("src/App/Made.cs", "class Made;", changed);
          await DiffAsync(changed)
          await ApplyAsync(changed)

        What edits made elsewhere did since an earlier call that ran `var before = Solution;`:
          await DiffAsync(before, Solution)

        When a long input doesn't compile, don't send it again. Pass the wrong piece as `replace` and the right one as `code`.

        Notes at the end of an answer say when it is incomplete, was cut, or uses values from older code.
        """)]
    public async Task<CallToolResult> RunAsync(
        [Description("The C# statements to run. With `replace`, only the text to put in its place.")] string code,
        [Description("A text that the last input has exactly once. Runs that input with `code` in its place. Only after a compile error.")] string? replace = null,
        [Description("A solution, a project, or a directory. The default is the directory the server started in.")] string? path = null,
        [Description("Forget everything from earlier calls first.")] bool reset = false,
        [Description("Stop the code after this many seconds.")] int timeoutSeconds = RunRequest.DefaultTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (replace is not null)
            {
                if (_failed is not { } failed)
                {
                    return Result("There is nothing to correct: the last input compiled. Nothing ran now. Send the code without `replace`.", isError: true);
                }

                var places = replace.Length == 0 ? 0 : failed.Code.Split(replace).Length - 1;
                if (places != 1)
                {
                    return Result($"The text to replace is {places} times in the last input, not once. Nothing ran.", isError: true);
                }

                code = failed.Code.Replace(replace, code, StringComparison.Ordinal);
                path ??= failed.Path;
            }

            var request = new RunRequest(Path.GetFullPath(path ?? "."), code, _session, reset, timeoutSeconds);
            _failed = null;
            var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response is RunResponse { Outcome: RunOutcome.CompileError })
            {
                _failed = (code, request.Path);
            }

            return response switch
            {
                RunResponse run => Result(string.Join('\n', [run.Text.TrimEnd(), .. run.Notes, .. LossOf(run, reset)]), run.Outcome != RunOutcome.Completed),
                ErrorResponse error => Result(error.Message, isError: true),
                var other => throw new InvalidOperationException($"Unexpected answer {other.GetType().Name}."),
            };
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            return Result(e.Message, isError: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private string[] LossOf(RunResponse run, bool reset) =>
        !_used.Add(run.Solution) && run.IsNewSession && !reset
            ? ["NEW SESSION: the earlier one was closed, and its variables are gone. It was unused for long, its code didn't stop, or the daemon ended."]
            : [];

    private async Task<Response> SendAsync(Request request, CancellationToken cancellationToken)
    {
        var fresh = _daemon is null;
        _daemon ??= await DaemonLauncher.ConnectAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _daemon.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestNotSentException) when (!fresh)
        {
            await CloseAsync().ConfigureAwait(false);
            return await SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // After a failure or a cancelled call, the connection may still carry the old answer.
            await CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task CloseAsync()
    {
        if (_daemon is { } daemon)
        {
            _daemon = null;
            await daemon.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static CallToolResult Result(string text, bool isError) =>
        new() { Content = [new TextContentBlock { Text = text }], IsError = isError };
}
