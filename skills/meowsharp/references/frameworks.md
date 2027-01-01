# What a framework calls

ASP.NET Core calls code that no other code calls: middleware, options,
controllers, and background services. The call graph has no steps to
them. Add the steps that your question needs as `links`.

The names in the index have the types of their parameters, so text
patterns over the names are often enough. These rules cover requests
that reach middleware and options that are configured at their first
use. Extend them for the conventions of the project.

The example plants a small web application, because the shop has none.

```csharp
// Steps that ASP.NET Core and the options take, from the names in the index alone.
(List<(SymbolName From, SymbolName To)> Links, int Unknown) FrameworkCalls(ReferenceIndex index)
{
    var members = index.Declarations.Select(d => d.Name).Distinct().ToList();
    string TypeOf(string id) => id[2..].Split('(')[0] is var name ? name[..Math.Max(0, name.LastIndexOf('.'))] : "";
    var links = new List<(SymbolName, SymbolName)>();

    // Every request goes through every middleware, as far as the code tells.
    var middleware = members.Where(m => Regex.IsMatch(m.Id, @"^M:.*\.Invoke(Async)?\(Microsoft\.AspNetCore\.Http\.HttpContext[,)]")).ToList();
    var requests = index.All.Select(r => r.To).Where(t => Regex.IsMatch(t.Id, @"^M:System\.Net\.Http\.(Json\.)?HttpClient\w*\.\w+Async")).Distinct().ToList();
    links.AddRange(requests.SelectMany(r => middleware.Select(m => (r, m))));

    // The first use of options runs all that configures them.
    var configure = members.Where(m => index.BasesOf(m).Any(b => Regex.IsMatch(b.Id, @"^M:.*Options\.I(Async)?(Post)?Configure\w*Options`1\.")))
        .ToLookup(m => Regex.Match(m.Id, @"\((?:System\.String,)?([^,)]+)").Groups[1].Value);
    var taken = members.Where(m => m.Id.Contains(".#ctor("))
        .SelectMany(m => Regex.Matches(m.Id, @"Microsoft\.Extensions\.Options\.IOptions(?:Monitor|Snapshot)?\{([^{}]+)\}").Select(o => (Type: TypeOf(m.Id), Options: o.Groups[1].Value)))
        .Distinct().ToLookup(x => x.Type, x => x.Options);
    var readers = index.All.Where(r => Regex.IsMatch(r.To.Id, @"^[PM]:Microsoft\.Extensions\.Options\.IOptions\w*`\d\.(Value|CurrentValue|Get)")).Select(r => r.From).Distinct().ToList();
    links.AddRange(readers.SelectMany(r => taken[TypeOf(r.Id)].SelectMany(o => configure[o]).Select(c => (r, c))));
    return (links, readers.Count(r => !taken[TypeOf(r.Id)].Any()));
}

var web = AddFile("Web.cs", """
    namespace Microsoft.AspNetCore.Http { public class HttpContext; }
    namespace Microsoft.Extensions.Options
    {
        public interface IOptions<T> { T Value { get; } }
        public interface IConfigureOptions<T> { void Configure(T options); }
    }
    namespace Web
    {
        using Microsoft.AspNetCore.Http;
        using Microsoft.Extensions.Options;
        public class Limits { public int Max; }
        public class LimitsSetup : IConfigureOptions<Limits> { public void Configure(Limits limits) => limits.Max = Disk.Read(); }
        public class Gate(IOptions<Limits> limits) { public Task InvokeAsync(HttpContext context) => Task.Delay(limits.Value.Max); }
        public static class Disk { public static int Read() => 1; }
        public class Tests { public Task Opens(HttpClient client) => client.GetStringAsync("/"); }
    }
    """);
var (links, unknown) = FrameworkCalls(await ReferencesAsync(web));
Console.WriteLine($"{links.Count} links, {unknown} use(s) of options not understood");
var requests = await CallsAsync(links: links, solution: web);
requests.Path(await NameAsync("Tests.Opens", web), await NameAsync("Disk.Read", web))
```

```text
2 links, 0 use(s) of options not understood
Web.cs:15: M:Web.Tests.Opens(System.Net.Http.HttpClient) calls M:System.Net.Http.HttpClient.GetStringAsync(System.String)
  M:System.Net.Http.HttpClient.GetStringAsync(System.String) can lead to M:Web.Gate.InvokeAsync(Microsoft.AspNetCore.Http.HttpContext)
  M:Web.Gate.InvokeAsync(Microsoft.AspNetCore.Http.HttpContext) can lead to M:Web.LimitsSetup.Configure(Web.Limits)
Web.cs:12: M:Web.LimitsSetup.Configure(Web.Limits) calls M:Web.Disk.Read
```

- **They are possible steps, not certain ones.** Every request seems to
  go through every middleware. A test that reaches a member this way may
  not run it.
- **Report what the rules didn't understand**, as `unknown` does here.
  Options from `GetRequiredService` and lambdas in `Configure<T>(...)`
  aren't linked. Options that only the framework reads have no caller
  either.
- **Controllers** aren't linked, because only the route tells which
  action a request reaches. Treat the public methods of a controller as
  places where a way can start.
- **Services.** A call of an interface leads to each implementation,
  also to those that aren't registered. Use `where` and `maxTargets` to
  keep the graph small, or remove what your registrations rule out.
