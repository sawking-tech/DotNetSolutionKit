# Upgrade engine benchmarks

Measured upgrade timings of `dotskit` across releases, cache states, and solution sizes, separating the upgrade engine itself from MSBuild compilation (`ReferenceRepair` / build gates).

## Methodology

All runs executed on Windows 11 with .NET 10 SDK (`10.0.100`) using Release builds of `SawKing.DotsKit.Tool`, each in a clean `git worktree` on reusable multi-service stands.

- Cold runs clear `%LOCALAPPDATA%\dotskit\outputs` beforehand; warm runs reuse cached template trees from the previous run.
- `--no-build` measures `dotskit` alone (staging, planning, `PlanValidator`, git 3-way merge, solution membership, JSONL logging). Full runs add `dotnet build` (`ReferenceRepair`), which scales with the solution's project count (~20s for 1 service, ~55-60s for 4 services with custom projects).

## Release-over-release comparison (`dotskit` 2.9.2 -> 3.0.0 -> 4.0.0-beta.1)

### Pure engine (`--no-build`, real NuGet `.nupkg`)

| Scenario | Cache | `dotskit 2.9.2` | `dotskit 3.0.0` | `dotskit 4.0.0-beta.1` | vs `3.0.0` |
|---|---|---:|---:|---:|---|
| `v2.7.0 -> 2.8.0` (1 service) | cold | 28.74s | 29.53s | **16.77s** | **-43% (1.76x faster)** |
| `v2.7.0 -> 2.8.0` (1 service) | warm | 7.92s | 8.10s | **8.25s** | parity (~8s) |
| `v2.9.2` marketplace -> `3.0.0` (4 services + 2 custom) | cold | n/a | 54.17s | **34.02s** | **-37% (-20.15s, 1.59x faster)** |
| `v2.9.2` marketplace -> `3.0.0` (4 services + 2 custom) | warm | n/a | 17.01s | **21.84s** | +4.8s (concurrent NTFS cache copy + JSONL/validator) |

### Full upgrade with MSBuild `ReferenceRepair` (real NuGet `.nupkg`)

| Scenario | Cache | `dotskit 3.0.0` | `dotskit 4.0.0-beta.1` | vs `3.0.0` |
|---|---|---:|---:|---|
| `v2.7.0 -> 2.9.2` (1 service) | cold | 86.11s | **43.17s** | **-50% (2.0x faster)** |
| `v2.9.2` marketplace -> `3.0.0` (4 services + 2 custom) | cold | 116.99s | **78.88s** | **-33% (-38.1s)** |

JSONL phase telemetry on a warm `v2.7.0 -> 2.9.2` full run breaks down the total wall-clock cleanly:
- `From` staging (cache hit): **0.73s**
- `To` staging (cache hit): **1.63s**
- `WithRegistry` + `Split` + `Covered` + `Build` (plan assembly + `PlanValidator`): **1.20s**
- Git 3-way merge + `All.sln` update: **3.20s**
- `dotskit` engine subtotal: **~7.2s**
- `dotnet build` (`ReferenceRepair`): **20.24s**

## Per-module optimization breakdown in 4.0.0-beta.1

Measured on a cold 5-service (63-project, full capabilities + 2 custom projects) `v3.0.0 -> v4` upgrade (`--all-at-once`, 610 changed files, 0 merge conflicts):

| Optimization & module | Before | After | Gain |
|---|---:|---:|---|
| `Generation / Template` (`ITemplate.TryCloneInstalled` hive cloning) | 57.08s (`10` `dotnet new install`) | 47.21s (`2` `dotnet new install`) | **-9.87s (-17%)** |
| `Solutions / Staging` (`SolutionProjects.InTree` skipping `dotnet sln add` in staging) | `10` `dotnet sln` calls | `0` `dotnet sln` calls | eliminates per-service MSBuild sln overhead |
| `Core / PlanBuilder` (concurrent `From` + `To` staging) | 47.21s | **35.10s** | **-12.11s (-26%; -38.5% cumulative)** |
| `Merging / Execution` (git 3-way merge of 610 files) | - | **4.56s** | ~13% of total run |
| `Core / Planning` (warm cache, 610-732 files across 5 services) | - | **3.8s - 6.4s** | linear in file count |

## Expected duration at a glance

- A single-service solution takes ~15-20s cold (`--no-build`), ~40-45s cold with MSBuild `ReferenceRepair`, and ~8s on warm cache.
- A 4-5 service solution (40-65 projects) takes ~34-35s cold (`--no-build`), ~75-80s cold with MSBuild `ReferenceRepair`, and ~20s on warm cache.
- Jumping directly from `v2.9.2` marketplace + 2 custom projects to `v4` (`--all-at-once`) completed in 74.79s with 0 merge conflicts, `dotnet build -warnaserror` exit 0 (25.66s), and 377+ generated solution unit tests passing.
