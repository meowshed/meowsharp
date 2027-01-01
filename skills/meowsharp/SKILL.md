---
name: meowsharp
description:
  Search, analyze, and refactor C# with the MeowSharp MCP tool `csharp`,
  which runs C# scripts against a .NET solution loaded in Roslyn. Use it
  for any refactoring of C#, single or bulk, such as renaming, moving
  code, changing a signature with its call sites, or migrating an API
  across a solution, and for custom refactorings and codemods that no
  IDE offers. Use it for custom static analysis, such as finding
  callers, implementations, unused code, or any pattern in syntax or
  meaning, and to check for build errors and warnings without a build.
---

# MeowSharp

The tool `csharp` runs your C# next to a solution that stays loaded in
Roslyn. You write the query or the refactoring yourself, with Roslyn's
whole public API.

There is no fixed list of analyses and refactorings. When the one you
need doesn't exist, write it: a rule that only this project has, or a
change that follows its conventions. A script of twenty lines that
changes two hundred places is safer than two hundred edits, because
Roslyn knows what each name means and the diff shows every new error.

## When to use it

- **Use it first** when the answer depends on types or on a rule that
  you have to write: what type an expression has, which parameter is
  never used, which calls a migration has to touch. Here it saves the
  most, because the other way is to build your own analyzer.
- **Use it** when many members share a name: who calls this, what
  implements it, which code reads a property.
- **Use text search** when the name is rare or the declaration says it
  all, such as the classes that name a base class. It is as right and
  needs fewer steps.
- **Use it for refactorings**, from one rename to a bulk change of the
  whole solution, also for those that you have to invent.
- **Use it for custom analysis**: a rule of the project, a measure, or
  the list of places that a migration has to touch.
- **Use it to check** any change.
- **Check edits made elsewhere** from the shell with `meowsharp check`.
  It shows the errors and warnings that are new since
  `meowsharp check --start`, and nothing when there are none.
- **Use text search also** for words in comments, texts, and files that
  aren't C#. A refactoring doesn't change those.
- **Use your ordinary edit tool** for a small edit that you can see in
  full. Then check it with `DiagnosticsAsync`.

## Work in this order

1. Find the code by its name.
2. Make a changed solution. Nothing is written yet.
3. Look at `DiffAsync`. Go on until it shows no new errors.
4. Write it with `ApplyAsync`.
5. Run the tests of the project. Diagnostics don't find wrong logic.

You don't need a build to see whether the change compiles. When the code
compiled before, a diff with no new errors and without the note
`INCOMPLETE` says the same, and it is faster.

```csharp
await SourceAsync("OrderService.Submit")
```

```text
// OrderService.cs:5
    public void Submit(Order order)
    {
        order.PaidAt = DateTime.Now;
        store.Save(order);
    }
```

```csharp
var changed = await ReplaceAsync("OrderService.Submit", "DateTime.Now", "DateTime.UtcNow");
await DiffAsync(changed)
```

```text
1 file(s) differ. Diagnostics: 0 new, 0 gone.
--- OrderService.cs
+++ OrderService.cs
@@ -4,7 +4,7 @@
 {
     public void Submit(Order order)
     {
-        order.PaidAt = DateTime.Now;
+        order.PaidAt = DateTime.UtcNow;
         store.Save(order);
     }

```

```csharp
await ApplyAsync(changed)
```

```text
1 file(s) differ, written. Diagnostics: 0 new, 0 gone.
--- OrderService.cs
+++ OrderService.cs
@@ -4,7 +4,7 @@
 {
     public void Submit(Order order)
     {
-        order.PaidAt = DateTime.Now;
+        order.PaidAt = DateTime.UtcNow;
         store.Save(order);
     }

```

## What to know

- **Session.** Variables, functions, and types stay for the next call.
  When an input fails, none of its variables stay, but files it wrote
  do.
- **A long input that doesn't compile** isn't sent again. Pass the wrong
  piece as `replace` and the right one as `code`. Nothing of the input
  ran before.
- **Value.** Only an expression at the end without a semicolon is
  printed. Print more with `Console.WriteLine`.
- **`Solution` is a snapshot** of the disk at the start of the call. It
  never changes in place: each edit returns a new one. Pass that on to
  the next edit, or the first edit is lost.
- **Old values.** A symbol or a document belongs to the snapshot it came
  from. After a change, find it again. The note `OLD CODE` names the
  variables to doubt.
- **Names.** `Order.Submit(string)` picks an overload, and `Order.Order`
  is the constructor. When a name doesn't fit, the error lists those
  that do.
- **Members of Roslyn.** Don't guess twice. A compile error lists what
  exists, and `typeof(Renamer).GetMethods()` lists the rest.
- **Notes** at the end of an answer count. After `INCOMPLETE`, a search
  that finds nothing proves nothing. Do what the note says first, such
  as `dotnet restore` or a build. The full text comes once in a session,
  then a short line.
- **`NEW SESSION`** means that the daemon was started again. Declare
  your variables and functions again.
- **Long answers are cut.** Count first, then select.
- **An analysis that finds nothing proves nothing** until it has found a
  defect that you planted. [How](references/analysis.md).
- **Order.** Roslyn returns references and documents in any order. Sort
  what you compare or show.
- **Refused writes.** When `ApplyAsync` says that a file changed,
  somebody else edited it. Make the change again from `Solution`.
- **Project files** aren't changed by `ApplyAsync`. Edit them as text.

## More examples

- [Search](references/search.md): callers, implementations, references,
  outlines, and the index for questions about the whole solution.
- [Analysis](references/analysis.md): diagnostics, your own rules in
  syntax and meaning, unused code, the way from one member to another,
  data flow.
- [Frameworks](references/frameworks.md): calls that ASP.NET Core makes
  and no code shows.
- [Refactoring](references/refactoring.md): rename, signatures, your own
  bulk changes, moving types, checking edits.
