# Ten services: the template alone against dotskit

How a team gets a ten-service solution, what each way costs and breaks, measured on this machine on
2026-12-02. The template's sources are the 3.0.0-rc of this branch, installed into an isolated hive
(`--debug:custom-hive`); the tool is `tool/DotsKit/bin/Debug/net8.0/dotskit.dll` with
`DOTSKIT_TEMPLATE_SOURCE` pointing at `template/`. Flags were the same in both runs: the outbox, object
storage, ClickHouse, MongoDB, feature flags, hierarchy rules, xUnit, Kubernetes, SQL Server, and ten
services: Orders, Catalog, Billing, Identity, Shipping, Notifications, Reporting, Inventory, Pricing,
Search.

## The two routes

Measured twice each way; the template's second run is the one below, its names passed on every call.

| Step | The template alone | dotskit new |
| --- | --- | --- |
| First call: the solution and Orders | 9.3 s | 1 m 52 s |
| Each further service | 14.0-14.5 s | 1 m 40 s - 3 m 33 s, growing |
| Nine further services | 2 m 08 s | 21 m 45 s |
| The build | 57 s | inside every step |
| **Total, built** | **3 m 17 s** | **23 m 37 s** |

Both ends hold 84 projects and 84 entries in `All.sln`, and both end with a solution that builds.

## What breaks on the template route

1. **A service takes the template's defaults, not the solution's names.** `dotnet new DotNetSolutionKit
   -S Catalog` in a solution with `ST.Demo.Common` generates `MyCompany.Product.Catalog` and its code
   refers to `MyCompany.Product.Common`: 279 build errors, and nothing looks wrong in the file tree
   until the build. The template has no state between runs; the names of the solution live in its
   files. Repeating `-N ST -P Demo` on every call gives the right names - the checked run took exactly
   that and ends green. So the names are not read from the solution: a person keeps them in a script
   or memorizes them, and a wrong one fails only at the build, or worse, in the solution file, whose
   entries then point at folders the names never made (seen: 45 errors of a stale `All.sln`).
2. **A flag whose part is outside the service folder is not brought.** The run ends with the manual
   note: "A flag whose part lives outside the folder - Messaging, Hangfire, MongoDB, ClickHouse,
   Storage, the credential store - is added with dotskit new". The checked run put every flag on the
   first call, where the shared parts are made, and the final build is green.
3. **Nothing on the route checks the build.** The template route's generation is 2 m 20 s; a team finds
   any mistake on its first `dotnet build`, with the services already in `All.sln`.
4. **The solution file is edited by the post-action on every call**, through `dotnet sln add`, one
   project at a time: that is where most of the 14 s per service goes.

## What costs on the dotskit route

1. **Each `dotskit new` builds the whole solution** (84 projects by the last call: 43 s of the last
   step's 3 m 33 s). The step is a merge, and a merge is checked by a build - that is by design, and
   it is why the route says "Written; the solution builds" ten times.
2. **The step grows with the solution**: 1 m 40 s at 39 projects, 3 m 33 s at 79. The generation,
   the merge and the build all grow together.
3. **The uncommitted solution is refused**: a call right after the first one failed with "The git
   working tree has uncommitted changes". The first `dotskit new` leaves the solution uncommitted
   (its own commit covers the merge, not the files it wrote first), so the second call is refused
   until a person commits. On the template route the post-action does not care.
4. **The start of every call used to cost 40-48 s** on this machine: the sweep of abandoned run
   folders stopped at git's read-only objects and failed on every folder, every time. Fixed in
   `c3ce81e`; the numbers above are measured with the fix.

## The strategy, without the tool

The template route is right when the solution is new and nothing but the template's own output is in
it. Its shape:

```bash
dotnet new install ./template --debug:custom-hive "$HIVE"
git init && git config user.name ... && git config user.email ...

# Once: the solution and the first service, every flag the solution shares.
dotnet new DotNetSolutionKit -N ST -P Demo -S Orders --solution \
  --messaging rabbitmq:outbox --storage --clickhouse --mongodb \
  --feature-flags --hierarchy-rules --test-framework xunit --deploy k8s --database mssql \
  --allow-scripts yes --debug:custom-hive "$HIVE"
git add -A && git commit -m "solution with Orders"

# Each further service: the solution's names on every call, never left to the defaults.
for s in Catalog Billing Identity Shipping Notifications Reporting Inventory Pricing Search; do
  dotnet new DotNetSolutionKit -N ST -P Demo -S "$s" \
    --messaging rabbitmq:outbox --storage --clickhouse --mongodb \
    --feature-flags --hierarchy-rules --test-framework xunit --deploy k8s --database mssql \
    --allow-scripts yes --debug:custom-hive "$HIVE"
  git add -A && git commit -m "service $s"
done

dotnet build src/services/ST.Demo.All.sln
```

The rules behind it:

- **The names of the solution go on every call.** `-N` and `-P` are not remembered; the defaults
  silently make a second product inside the first.
- **A flag whose part is outside a service folder belongs to the solution's first call.** The template
  says so itself, one line above the generated tree; a flag set later has no shared part to land in.
- **Commit after every call.** It is the only record of what a call changed, and it is what makes the
  build errors readable when they come.
- **Build after the last call, not after each**: the route has no check of its own, and a build tells
  the whole tree at once. If the solution is large, build per service while the tree is small: the
  errors are then about one call.
- **Keep this as a script in the repository.** The route's weakness is a call without a name or
  without a flag; a script is where those live so no one retypes them.

## When to take the tool anyway

`dotskit new` costs about seven times the template route here (23 m 37 s against 3 m 17 s), all of it in
merges and builds the template route never does. It pays where the solution already holds the team's
code - a new service beside existing ones, a flag joined to a service that has code in it, an upgrade
between versions - because then the merge is the work and a build inside every step is the point. For
a bare ten-service scaffold with nothing to keep, the template route is the faster one, with the four
rules above.

## Reproduce

- The timings: `C:/t/tpl10b-timings.txt` (template, the checked run), `C:/t/tpl10-timings.txt` (the
  first run, whose names were left to the defaults) and `C:/t/dk10-timings.txt` (the tool).
- The scripts: `C:/t/tpl10b-run.sh`, `C:/t/tpl10-run.sh`, `C:/t/dk10-run.sh`.
- The trees: `C:/t/tpl10b`, `C:/t/tpl10`, `C:/t/dk10`; all are outside the repository and may be
  removed.
