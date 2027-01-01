# Analysis

Diagnostics cover the rules that the project already has. For any other
question, write the rule as a script.

The examples run in this order against a small shop.

## Before you trust an analysis

An analysis that finds nothing may be right or broken, and both look the
same.

- **Look at the rules the project has.** A rule that an analyzer already
  checks needs no script. `.editorconfig` names them, and
  `DiagnosticsAsync` runs them.
- **Plant a defect.** `AddFile` puts a file with the defect into a
  changed solution. Nothing is written. Add a correct twin too: the
  analysis has to find the one and leave the other.
- **Write the analysis as a function of a solution.** It then runs on
  the planted solution and on the real one, and again after an edit,
  without sending it twice.
- **Count, then print.** Show the number and the first few. A list of
  thousands is cut, and nobody reads it.
- **Read some of the findings in the code**, and say how many you read.
- **Say what the analysis can't see**, such as reflection or what the
  framework calls.

This rule finds code that blocks on a task. The planted file shows that
it works, so the empty answer for the shop means something.

```csharp
async Task<List<string>> FindBlocking(Solution solution)
{
    var found = new List<string>();
    foreach (var document in solution.Projects.SelectMany(p => p.Documents))
    {
        var model = await document.GetSemanticModelAsync(Cancellation);
        var root = await document.GetSyntaxRootAsync(Cancellation);
        foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (model.GetSymbolInfo(access).Symbol is IPropertySymbol { Name: "Result", ContainingType: { Name: "Task" } })
            {
                found.Add($"{document.Name}: {access}");
            }
        }
    }

    return found;
}

var planted = AddFile("Planted.cs", """
    class Planted
    {
        int Bad(Task<int> task) => task.Result;
        async Task<int> Good(Task<int> task) => await task;
    }
    """);
Console.WriteLine($"planted: {string.Join(", ", await FindBlocking(planted))}");
Console.WriteLine($"shop: {(await FindBlocking(Solution)).Count}");
```

```text
planted: Planted.cs: task.Result
shop: 0
```

## Errors and warnings of the build

They come with the settings and the analyzers of each project.

```csharp
await DiagnosticsAsync()
```

```text
OrderService.cs:31: Warning CS0168: The variable 'unused' is declared but never used
```

## A pattern in the syntax

Syntax is enough when the shape of the code is the question. This finds
exceptions that vanish.

```csharp
var roots = await Task.WhenAll(Solution.Projects.SelectMany(p => p.Documents).Select(d => d.GetSyntaxRootAsync()));
roots.SelectMany(r => r.DescendantNodes().OfType<CatchClauseSyntax>())
    .Where(c => c.Block.Statements.Count == 0)
```

```text
OrderService.cs:17: catch (InvalidOperationException)
        {
        }
```

## A pattern in the meaning

Ask the semantic model when a name alone could mean something else. This
finds each use of the local time, however it is written.

```csharp
foreach (var document in Solution.Projects.SelectMany(p => p.Documents))
{
    var model = await document.GetSemanticModelAsync();
    var root = await document.GetSyntaxRootAsync();
    foreach (var name in root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.Text == "Now"))
    {
        if (model.GetSymbolInfo(name).Symbol is IPropertySymbol { ContainingType: { Name: "DateTime" } })
        {
            Console.WriteLine($"{document.Name}: {model.GetEnclosingSymbol(name.SpanStart)}");
        }
    }
}
```

```text
OrderService.cs: Shop.OrderService.Submit(Shop.Order)
```

## Code that nothing uses

Nothing here proves that code is unused: reflection, serializers, and
other solutions leave no reference. Leave public members out.

```csharp
var unused = new List<ISymbol>();
foreach (var project in Solution.Projects)
{
    var members = await SymbolFinder.FindSourceDeclarationsAsync(project, _ => true, SymbolFilter.Member);
    foreach (var member in members.Where(m => m.DeclaredAccessibility is Accessibility.Private or Accessibility.Internal
        && m.CanBeReferencedByName && !m.IsImplicitlyDeclared && !m.IsOverride))
    {
        var references = await SymbolFinder.FindReferencesAsync(member, Solution);
        if (!references.SelectMany(r => r.Locations).Any())
        {
            unused.Add(member);
        }
    }
}
unused
```

```text
OrderService.Round(decimal) at OrderService.cs:24
```

## The way from one member to another

Questions about behavior, such as whether a request can reach a blocking
call, follow calls. `CallsAsync` gives the call graph, and `Path` the
shortest way.

```csharp
var calls = await CallsAsync();
calls.Path(await NameAsync("Checkout.Run"), await NameAsync("MemoryStore.Save"))
```

```text
Checkout.cs:7: M:Shop.Checkout.Run(Shop.Order) calls M:Shop.OrderService.Submit(Shop.Order)
OrderService.cs:8: M:Shop.OrderService.Submit(Shop.Order) calls M:Shop.IOrderStore.Save(Shop.Order)
  M:Shop.IOrderStore.Save(Shop.Order) can be M:Shop.MemoryStore.Save(Shop.Order)
```

- `Reaching` has all that can reach a member, and `ReachedFrom` all that
  a member can reach. `CallersOf` and `CalleesOf` go one step.
- A step with `IsCertain` is in the code. The others are only possible,
  such as from an interface to one of its implementations.
- After `LEFT OUT`, a way that isn't found proves nothing. The note
  names members with more than 20 implementations. Pass `maxTargets` to
  follow them, and expect that almost everything is connected then.
- Pass `where` to choose the places that count, such as those outside of
  tests.
- What the framework calls has no caller here: middleware, controllers,
  options, event handlers, and background services. Add such steps as
  [links](frameworks.md).

## The tests that reach a member

Use this to see which tests to run first after a change. The tests here
are only an example in memory.

```csharp
async Task<IEnumerable<object>> TestsOf(string name, Solution solution)
{
    var isTest = new System.Text.RegularExpressions.Regex(@"\.(Fact|Theory|Test|TestCase|TestMethod)Attribute\.#ctor");
    var tests = (await ReferencesAsync(solution)).All.Where(r => isTest.IsMatch(r.To.Id)).Select(r => r.From).ToHashSet();
    var steps = (await CallsAsync(solution: solution)).Reaching(await NameAsync(name, solution));
    return steps.Select(s => s.From).Distinct().Where(tests.Contains).Select(t => (object)t);
}

var tested = AddFile("Tests.cs", """
    namespace Shop;
    class FactAttribute : Attribute;
    class CheckoutTests
    {
        [Fact] public void Pays() => new Checkout(new OrderService(new MemoryStore())).Run(new Order(1, 2));
        [Fact] public void Adds_up() => Checkout.Total([], 0);
    }
    """);
await TestsOf("MemoryStore.Save", tested)
```

```text
M:Shop.CheckoutTests.Pays
```

- **Don't skip the other tests because of this list.** It misses tests
  that start another process, use reflection, or send a request. An
  empty list doesn't mean that no test covers the member.
- **The list can be far too long.** In a large web application, with
  [links](frameworks.md), it had 618 of 4,359 tests for a change that
  broke 10. Then run the tests of the changed project and of those that
  depend on it.
- **Without links**, it also misses what dependency injection and the
  framework connect.

## What a piece of code reads and writes

This tells which parameters and results a method needs when you extract
these statements.

```csharp
var total = (IMethodSymbol)await FindAsync("Checkout.Total");
var body = ((MethodDeclarationSyntax)await total.DeclaringSyntaxReferences[0].GetSyntaxAsync()).Body;
var semantics = await Solution.GetDocument(body.SyntaxTree).GetSemanticModelAsync();
var flow = semantics.AnalyzeDataFlow(body.Statements.OfType<ForEachStatementSyntax>().Single());
$"in: {string.Join(", ", flow.DataFlowsIn.Select(s => s.Name))}; out: {string.Join(", ", flow.DataFlowsOut.Select(s => s.Name))}"
```

```text
in: orders, discount, sum; out: sum
```
