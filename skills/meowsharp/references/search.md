# Search

The examples run in this order against a small shop.

## An outline of a type

```csharp
var service = (INamedTypeSymbol)await FindAsync("OrderService");
service.GetMembers().Where(m => m.CanBeReferencedByName && !m.IsImplicitlyDeclared)
```

```text
OrderService.Submit(Order) at OrderService.cs:5
OrderService.Cancel(int) at OrderService.cs:11
OrderService.Round(decimal) at OrderService.cs:24
```

## Who calls a method

`FindCallersAsync` also finds calls through an interface.

```csharp
var save = await FindAsync("MemoryStore.Save");
(await SymbolFinder.FindCallersAsync(save, Solution))
    .SelectMany(c => c.Locations.Select(l => (c.CallingSymbol, l)))
```

```text
OrderService.Submit(Order) at OrderService.cs:5 | OrderService.cs:8
```

## What implements an interface, and what derives from a class

```csharp
var store = (INamedTypeSymbol)await FindAsync("IOrderStore");
await SymbolFinder.FindImplementationsAsync(store, Solution)
```

```text
MemoryStore at MemoryStore.cs:3
```

For a class, use `FindDerivedClassesAsync`, and for a virtual method,
`FindOverridesAsync`.

## Where a property is set

A reference is only a place. The syntax around it tells what happens
there.

```csharp
var paid = await FindAsync("Order.PaidAt");
var uses = new List<string>();
foreach (var place in (await SymbolFinder.FindReferencesAsync(paid, Solution)).SelectMany(r => r.Locations))
{
    var root = await place.Document.GetSyntaxRootAsync();
    var assignment = root.FindNode(place.Location.SourceSpan).FirstAncestorOrSelf<AssignmentExpressionSyntax>();
    var isSet = assignment is not null && assignment.Left.Span.Contains(place.Location.SourceSpan);
    uses.Add($"{(isSet ? "set" : "read")} {place.Document.Name}: {assignment ?? root.FindNode(place.Location.SourceSpan).Parent}");
}
uses.Order()
```

```text
read Checkout.cs: order.PaidAt
set OrderService.cs: order.PaidAt = DateTime.Now
```

## Which types the solution has

Loop over projects, not over references, and leave out generated files.

```csharp
foreach (var project in Solution.Projects)
{
    var types = await SymbolFinder.FindSourceDeclarationsAsync(project, _ => true, SymbolFilter.Type);
    foreach (var type in types.Where(t => !t.Locations[0].SourceTree.FilePath.Contains("/obj/")).OrderBy(t => t.ToDisplayString()))
    {
        Console.WriteLine($"{project.Name}: {type.ToDisplayString()}");
    }
}
```

```text
Shop: Shop.Checkout
Shop: Shop.IOrderStore
Shop: Shop.MemoryStore
Shop: Shop.Order
Shop: Shop.OrderPrinter
Shop: Shop.OrderService
```
