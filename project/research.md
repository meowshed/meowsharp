---
id: research
artifact: research
status: record
revised: 2026-12-31
---

# Research behind the vision

What we learned on 2026-12-31 before writing the [vision](vision.md): a
survey of published work and existing tools, and prototypes run on one
machine. It is a record of that day. New findings go to GitHub issues.

**Measured here** means a throwaway prototype on an Apple silicon laptop
with 16 cores, SDK 11.0.101 and Roslyn 5.13. Unless stated otherwise, it
ran on a generated solution of 20 projects, 2,000 files and 36,000
lines. Real code will give other numbers.

## Is there a place for it?

We found no public project that runs C# scripts against a loaded Roslyn
solution. The search covered GitHub, NuGet and the web, and can have
missed one.

- Roslyn MCP servers offer catalogs of fixed tools, from about 20 to
  171: [Roslynk][roslynk], [RoslynCodeLens][codelens],
  [Roslyn-Backed-MCP][backed], [SharpTools][sharptools].
- [csharp-mcp][csharp-mcp] has one tool that runs C#, but documents no
  loading of a solution. [Scry][scry] ran scripts against a workspace
  inside Visual Studio and was last changed in 2017.
- Roslyn's language server has a [daemon mode][lsp-daemon]. It serves
  editor requests, not scripts.
- The need is on record. A [Roslyn issue][analyzer-server] describes
  agents that run throwaway Roslyn programs over 1,300 projects, where a
  run takes an hour or more, mostly for loading. Another project
  [lists][gap] running C# against the loaded solution as a missing tool.

## When does a script beat fixed tools or text search?

- **Long and bulk work: yes.** Over 5,276 runs, letting models write
  code cut the cost of long tasks by 58% and raised success by 16 points
  ([Pydantic][pydantic], a vendor).
- **Single lookups and small edits: no.** The same test found code
  21–38% more expensive on three of five small tasks. On SWE-bench
  tasks, a tool that only runs code [tied on success][code-only].
- **Semantic search pays off when names collide.** Its gain over text
  search follows how ambiguous the names are, and text search did as
  well or better on [multi-file renames][grep-lsp]. That study used
  Python and TypeScript.
- **Token savings are not a safe promise.** With Roslynk available,
  Claude Code spent [7–11% more][roslynk-report] on one small solution.
- **Nobody has measured how well models write Roslyn scripts.** The
  whole idea rests on it.

## What goes wrong in existing tools?

- **Partial answers that look complete.** Microsoft's C# language server
  returned [partial references][partial] for about 47 seconds on 121
  projects, and the agent took them for the full set.
- **One target framework stands in for all.** A rename [lost the
  edits][ifdef] in the other `#if` branch.
- **A Roslyn older than the SDK** reported [65 false errors][old-roslyn]
  on valid code.
- **Locked DLLs** [break the user's build][locks].
- **Clients that start at once** each [launch a daemon][race].

## What can Roslyn do?

| Need                                                      | Finding                                                                                                           |
| --------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------- |
| Control flow, data flow, operations                       | Public API. Measured here: every method of the solution in 8 s                                                    |
| Analyzers of the project, and one defined inside a script | Public API. Measured here: a script's own analyzer over the solution in 4 s                                       |
| Points-to, value and dispose analysis                     | Public, in `Microsoft.CodeAnalysis.AnalyzerUtilities`                                                             |
| Taint analysis, a call graph of the whole program         | No public API. Has to be written                                                                                  |
| Rename, format, simplify, fix all                         | Public API                                                                                                        |
| Extract method, move type and other built-in refactorings | The classes are internal and work only through reflection                                                         |
| Change signature                                          | Internal. Has to be written                                                                                       |
| Razor                                                     | References are found through generated code. Rename leaves the `.cshtml` file unchanged and still reports success |
| F#, XAML, resx, project files                             | No semantic model                                                                                                 |

### The same errors and warnings as the build

Measured here on a small project: Roslyn reported the same diagnostics
in source files as `dotnet build`, 19 of 19 and 22 of 22 in two
configurations. File, line, severity and message all matched. The
project had an `.editorconfig` with rules for a single file, `NoWarn`,
warnings as errors, `#pragma`, two target frameworks, a source
generator, and an analyzer of its own that reads an MSBuild property.

Limits: errors of MSBuild and NuGet themselves (`MSB`, `NU`) never reach
Roslyn. An analyzer is read from its built DLL, so it can be older than
its source. Diagnostics without a file were not compared.

### Loading and staying current

- `MSBuildWorkspace` loads once. It has [no reload][reload] and no file
  watcher.
- A project that was not restored loaded with no references and no
  failure event.
- Measured here: 3 s to load and 1 s to compile the solution. After an
  edit in the project all others depend on, compiling it again took 41
  ms.
- Memory is the main limit. The process reached 1.4 GB after heavy
  analysis of this small solution, and users have reported [9 GB and
  more][memory] for Roslyn's language server on 30–40 projects.

### Running scripts

| Way                                                       | Next run    | Memory                                                |
| --------------------------------------------------------- | ----------- | ----------------------------------------------------- |
| `CSharpScript`                                            | about 20 ms | Never freed: 1.4 GB grew to 5 GB over 200 scripts     |
| A program in a collectible load context                   | about 10 ms | Freed: 199 of 200 contexts gone, no growth            |
| A chain of script compilations in one context per session | 10–80 ms    | Freed when the session closes: 60 of 60 contexts gone |

The last row is a REPL: variables, functions and types stay available in
later inputs, and a failed input leaves the session intact. It uses
public API only.

A script must share the process with the solution, or it loses the
loaded code that the daemon exists for. The daemon compiles the script,
so it can add a cancellation check to each loop and a stack check to
each function. Measured here, that stopped endless loops, also with a
catch-all inside, and turned endless recursion into an ordinary
exception. It does not cover code outside the script or running out of
memory.

### Writing changes

`TryApplyChanges` is unsafe for this. It overwrote a file that had
changed on disk and reported success, it writes files one by one, and
adding a file broke an SDK-style project. The daemon has to write files
itself. Checking a change to every file for new errors in memory took
1.3 s here.

### Several working copies

| Second copy, 3 files differ | Time  | Added memory |
| --------------------------- | ----- | ------------ |
| Loaded on its own           | 4.6 s | 122 MB       |
| Derived from the first      | 1.9 s | 19 MB        |

Deriving works while both copies have the same projects and packages.
The prototype did not solve that the documents keep the first copy's
paths. We found demand for working copies of one repository, and none
for several unrelated solutions at once.

## How do agents find and use a tool?

- In [one test][skills-trigger], agents didn't invoke an available skill
  in 56% of cases. What an agent must know belongs in the tool's
  description. Skills add depth.
- MCP annotations apply to a whole tool. A single tool that can write
  has to be marked as such, so some clients will ask before every query.
- Clients limit output and time. Codex stops a call after [60
  seconds][codex] by default.
- Vlie's agent installer shows what a careful one needs: edits that keep
  the user's comments and entries, a preview, a manifest of what it
  wrote, and a check that the result works.

[analyzer-server]: https://github.com/dotnet/roslyn/issues/85941
[backed]: https://github.com/sight-picture/Roslyn-Backed-MCP
[code-only]: https://arxiv.org/html/2607.10569
[codelens]: https://github.com/MarcelRoozekrans/roslyn-codelens-mcp
[codex]: https://developers.openai.com/codex/llms-full.txt
[csharp-mcp]: https://github.com/InfinityFlowApp/csharp-mcp
[gap]:
  https://github.com/GerardSmit/RoslynSense/blob/HEAD/docs/ide-gap-analysis.md
[grep-lsp]: https://arxiv.org/abs/2608.13568
[ifdef]:
  https://github.com/MarcelRoozekrans/roslyn-codelens-mcp/issues/752
[locks]: https://github.com/kooshi/SharpToolsMCP/issues/21
[lsp-daemon]:
  https://github.com/dotnet/roslyn/blob/main/src/LanguageServer/roslyn-language-server/README.md
[memory]: https://github.com/dotnet/vscode-csharp/issues/5733
[old-roslyn]: https://github.com/mrpmorris/Roslynk/issues/238
[partial]: https://github.com/dotnet/skills/issues/1492
[pydantic]: https://pydantic.dev/articles/why-code-mode-is-the-future
[race]: https://github.com/mrpmorris/Roslynk/issues/222
[reload]: https://github.com/dotnet/roslyn/issues/7842
[roslynk]: https://github.com/mrpmorris/Roslynk
[roslynk-report]:
  https://github.com/user-attachments/files/36827929/roslynk-report.md
[scry]: https://github.com/71/Scry
[sharptools]: https://github.com/kooshi/SharpToolsMCP
[skills-trigger]:
  https://vercel.com/blog/agents-md-outperforms-skills-in-our-agent-evals
