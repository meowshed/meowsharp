# Refactoring

The examples run in this order against a small shop. Each makes a
changed solution, and only `ApplyAsync` writes it.

## Rename

The renamer changes every reference and resolves conflicts.

```csharp
var submit = await FindAsync("OrderService.Submit");
var renamed = await Renamer.RenameSymbolAsync(Solution, submit, new SymbolRenameOptions(), "Pay");
await ApplyAsync(renamed)
```

```text
2 file(s) differ, written. Diagnostics: 0 new, 0 gone.
--- Checkout.cs
+++ Checkout.cs
@@ -4,7 +4,7 @@
 {
     public string Run(Order order)
     {
-        service.Submit(order);
+        service.Pay(order);
         return order.PaidAt is null ? "" : OrderPrinter.Print(order);
     }

--- OrderService.cs
+++ OrderService.cs
@@ -2,7 +2,7 @@

 public sealed class OrderService(IOrderStore store)
 {
-    public void Submit(Order order)
+    public void Pay(Order order)
     {
         order.PaidAt = DateTime.Now;
         store.Save(order);
```

With `new SymbolRenameOptions(RenameFile: true)`, the file of a type
gets the new name too.

## Several edits as one change

Pass the solution from one edit to the next.

```csharp
var s = await ReplaceAsync("Order.PaidAt", "DateTime?", "DateTimeOffset?");
s = await ReplaceAsync("OrderService.Pay", "DateTime.Now", "DateTimeOffset.UtcNow", s);
await DiffAsync(s)
```

```text
2 file(s) differ. Diagnostics: 0 new, 0 gone.
--- Order.cs
+++ Order.cs
@@ -6,5 +6,5 @@

     public decimal Total { get; } = total;

-    public DateTime? PaidAt { get; set; }
+    public DateTimeOffset? PaidAt { get; set; }
 }
--- OrderService.cs
+++ OrderService.cs
@@ -4,7 +4,7 @@
 {
     public void Pay(Order order)
     {
-        order.PaidAt = DateTime.Now;
+        order.PaidAt = DateTimeOffset.UtcNow;
         store.Save(order);
     }

```

```csharp
(await ApplyAsync(s)).NewDiagnostics
```

```text
(empty)
```

`RewriteAsync(name, code)` replaces a whole declaration, and
`AddFile(path, text)` adds a file. Both take a solution as well.

## Change a signature and its calls

`SolutionEditor` collects edits of syntax in many files. Edit the calls
before the declaration, all from the same `Solution`.

```csharp
var print = await FindAsync("OrderPrinter.Print");
var editor = new SolutionEditor(Solution);
foreach (var place in (await SymbolFinder.FindReferencesAsync(print, Solution)).SelectMany(r => r.Locations))
{
    var file = await editor.GetDocumentEditorAsync(place.Document.Id);
    var call = file.OriginalRoot.FindNode(place.Location.SourceSpan).FirstAncestorOrSelf<InvocationExpressionSyntax>();
    if (call is null)
    {
        Console.WriteLine($"Not a call, look at it: {place.Document.Name}");
        continue;
    }

    // The callback gets the current node, which matters when one call is inside another.
    file.ReplaceNode(call, (node, _) =>
        ((InvocationExpressionSyntax)node).AddArgumentListArguments(SyntaxFactory.Argument(SyntaxFactory.ParseExpression("\"EUR\""))));
}

var declaration = await print.DeclaringSyntaxReferences[0].GetSyntaxAsync();
var home = await editor.GetDocumentEditorAsync(Solution.GetDocumentId(declaration.SyntaxTree));
home.AddParameter(declaration, home.Generator.ParameterDeclaration("currency", SyntaxFactory.ParseTypeName("string")));
await ApplyAsync(editor.GetChangedSolution())
```

```text
2 file(s) differ, written. Diagnostics: 0 new, 0 gone.
--- Checkout.cs
+++ Checkout.cs
@@ -5,7 +5,7 @@
     public string Run(Order order)
     {
         service.Pay(order);
-        return order.PaidAt is null ? "" : OrderPrinter.Print(order);
+        return order.PaidAt is null ? "" : OrderPrinter.Print(order, "EUR");
     }

     public static decimal Total(IEnumerable<Order> orders, decimal discount)
--- OrderService.cs
+++ OrderService.cs
@@ -26,7 +26,7 @@

 public static class OrderPrinter
 {
-    public static string Print(Order? order)
+    public static string Print(Order? order, string currency)
     {
         int unused;
         return order is null ? string.Empty : $"{order.Id}: {order.Total}";
```

## A custom refactoring of the whole solution

This is the frame for any bulk change, such as moving to another API.
Find the places with the semantic model, then replace all nodes of a
file at once. List or count the places before you change them, and write
only when `DiffAsync` shows no new errors.

```csharp
var next = Solution;
foreach (var document in Solution.Projects.SelectMany(p => p.Documents))
{
    var root = await document.GetSyntaxRootAsync();
    var model = await document.GetSemanticModelAsync();
    var empty = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
        .Where(m => model.GetSymbolInfo(m).Symbol is IFieldSymbol { Name: "Empty", ContainingType.SpecialType: SpecialType.System_String })
        .ToList();
    if (empty.Count > 0)
    {
        next = next.WithDocumentSyntaxRoot(
            document.Id,
            root.ReplaceNodes(empty, (node, _) => SyntaxFactory.ParseExpression("\"\"").WithTriviaFrom(node)));
    }
}
await ApplyAsync(next)
```

```text
1 file(s) differ, written. Diagnostics: 0 new, 0 gone.
--- OrderService.cs
+++ OrderService.cs
@@ -29,6 +29,6 @@
     public static string Print(Order? order, string currency)
     {
         int unused;
-        return order is null ? string.Empty : $"{order.Id}: {order.Total}";
+        return order is null ? "" : $"{order.Id}: {order.Total}";
     }
 }
```

## Move a type to its own file

```csharp
var printer = await FindAsync("OrderPrinter");
var type = await printer.DeclaringSyntaxReferences[0].GetSyntaxAsync();
var moved = await RewriteAsync("OrderPrinter", "");
moved = AddFile("OrderPrinter.cs", $"namespace {printer.ContainingNamespace};\n\n{type}\n", moved);
await ApplyAsync(moved)
```

```text
2 file(s) differ, written. Diagnostics: 0 new, 0 gone.
--- /dev/null
+++ OrderPrinter.cs
@@ -0,0 +1,10 @@
+namespace Shop;
+
+public static class OrderPrinter
+{
+    public static string Print(Order? order, string currency)
+    {
+        int unused;
+        return order is null ? "" : $"{order.Id}: {order.Total}";
+    }
+}
--- OrderService.cs
+++ OrderService.cs
@@ -23,12 +23,3 @@

     private static decimal Round(decimal value) => Math.Round(value, 2);
 }
-
-public static class OrderPrinter
-{
-    public static string Print(Order? order, string currency)
-    {
-        int unused;
-        return order is null ? "" : $"{order.Id}: {order.Total}";
-    }
-}
```

`{type}` leaves out the comment above the type. Use `ToFullString()` to
keep it. The new file may need `using` lines, and `DiffAsync` shows when
it does.

## Check edits that you made with other tools

Keep the solution before you edit.

```csharp
var before = Solution;
```

```text
(done, no value)
```

After the edits, a later call compares.

```csharp
await DiffAsync(before, Solution)
```

```text
0 file(s) differ. Diagnostics: 0 new, 0 gone.
```
