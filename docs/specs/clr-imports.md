# .NET and NuGet imports in the editor

The experimental server built with `make test-local-engine` understands both
import schemes. Select a trusted workspace containing this `fscript.toml`.

```toml
[runtime]
permissions = ["Native"]

[[runtime.packages]]
name = "NodaTime"
version = "3.2.0"
mode = "library"
```

```fsharp
import dotnet::System.IO as IO
import nuget::NodaTime as Time

let date = Time.LocalDate 2026 12 25
let tomorrow = date.PlusDays 1
IO.Path.GetFileName "reports/daily.txt"
```

- For a generic class, supply its type arguments before requesting static
  members. With `System.Collections.Generic` imported as `G`,
  `G.Comparer<int>.` offers `Default`. Hover on a constructor such as
  `Bcl.Lazy<int> 42` shows signatures specialized to `int`.
- Hover on the opening bracket in `root[0]` to inspect CLR indexer
  signatures. Signature help uses the receiver type, and completion after
  `root[0].` uses the result type. Indexer accessors stay out of ordinary
  member suggestions. Analysis never executes the getter.
- With an engine that supports nested collections, hover shows every
  collection layer. For example, `Linq.Enumerable.Chunk [3;1;2] 2` has type
  `int list list`. Passing those rows to `Linq.Enumerable.SelectMany` with
  `(fun row -> row)` produces `int list`. Package imports use the same rules.
- Request completion after `dotnet::`, `nuget::`, an alias, a type, or a
  receiver. For example, `Time.` offers `LocalDate` and `date.` offers
  `PlusDays`. Only explicitly configured library roots contribute NuGet
  namespaces. Provider mode is the default.
- Completion includes supported explicitly implemented public interface
  members on concrete receivers, including `Dispose()`. A public member
  takes precedence when applicable. Use an interface-qualified call to resolve
  competing implementations. `use` is an ordinary identifier.
- Hover and signature help show projected FScript overloads. A question mark
  marks optional parameters in the display. Each named argument uses
  `(name: value)`. After `(`, completion inserts the name, colon and space.
  Completion and signature help track earlier arguments across lines and
  account for the piped input in calls such as `3.0 |> S.Math.Pow (y: 2.0)`. Local XML
  summaries are available when an adjacent or matching framework reference
  file and member entry can be found.
- Definition, references, document highlights and rename on the alias operate
  within the current file. They leave the namespace and member names intact.
  External source navigation and automatic import insertion are outside this scope.
- The server analyzes unsaved text, including open imported files. Changing
  or closing an imported file refreshes its dependents. Incomplete calls use
  best-effort completion while retaining diagnostics for the actual source.
- The compiler resolves overloads and reports invalid calls, unsupported
  signatures and missing library declarations. Manifest errors also appear on
  the configuration file. Environment info includes each package's mode.

The server honors the selected environment's permissions. Direct imports need
`Native`. Async calls also need `Threading`. Workspace trust is required before
restoring packages or registering providers. Analysis never evaluates script
calls or property getters. Manifest changes use the existing server restart
path, which replaces the package graph and metadata caches.

## Constant patterns

The compatible language parser folds scalar literal patterns such as
`21 + 21` before inference. Runtime operands in these expressions produce
a diagnostic. Use a guard for comparisons with a variable.

With a compatible engine, a pattern such as
`Rx.RegexOptions.IgnoreCase ||| Rx.RegexOptions.Multiline` matches one exact
value. The server treats the entire pattern as a constant with no local
bindings. Import resolution checks the member names and requires a single
`[Flags]` enum. For a subset test use a guard such as `when flags.has mask`.

## Named arguments in script functions

For direct calls to top-level FScript functions in the same file, a named
argument refers to the corresponding parameter. Definition, references,
highlighting and rename use the source identifier before argument reordering
and default insertion. Hover shows the declared parameter type when available.
A label on another function with the same spelling has its own declaration.
The label and the expression to the right of the colon resolve independently.
CLR parameter names belong to the imported API and cannot be renamed through
this binding.
