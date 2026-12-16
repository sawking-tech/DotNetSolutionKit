# Reference

One page of the tables a reader looks up: what `dotskit` runs, what its options do, and what the
template's parameters generate. The story of each is in its own document - [dotskit](tool.md) and
[generating a solution](template.md).

## dotskit: commands

| Command | What it does |
|---|---|
| `dotskit new -N <root> -P <product> -S <service> [flags]` | In a folder with no solution: makes one with this service. |
| `dotskit new -S <service> [flags]` | In a solution: adds the service, with the solution's names, database and deployment. |
| `dotskit new -S <service> --<flag> true` | In a solution: adds the flag to a service it has. The command of step 9 of the marketplace example: a capability wires into an existing service. |
| `dotskit init` | Describes a solution made with the template alone in `.dotskit/manifest.json`. |
| `dotskit upgrade` | Brings the solution to the tool's version of the template, keeping the team's changes. |
| `dotskit upgrade --to <version>` | Brings the solution to a release between, one part a run. |

Every command shows the files it will change and why, and asks before writing; `--yes` writes without
asking.

## dotskit: options

| Option | What it does |
|---|---|
| `--yes` | writes without asking, for CI |
| `--force` | resolves a conflict with the template's lines; the team's lines stay in git history, so it needs a clean tree and refuses `--allow-dirty` |
| `--no-build` | does not build the solution after writing |
| `--allow-dirty` | `new` and `upgrade`: runs on a working tree with uncommitted changes, committed beside the run and taken into the merge; a failed run puts them back uncommitted; `init` takes it as a no-op, for scripts that pass one flag set to every command |
| `--template-version 2.x.y` | `init`: the version the solution was made by, where it does not say it |
| `--to 2.x.y` | `upgrade`: the release to bring the solution to, not newer than the tool |
| `--conflict-style zdiff3` | `new` and `upgrade`: a conflict is marked with its base (`\|\|\|\|\|\|\| base`), as zdiff3 writes it; plain is the default |
| `--all-at-once` | `upgrade`: every part in one merge, instead of the shared files first, then a service folder at a time |
| `--continue` | `upgrade`: continue the upgrade stopped at its conflicts, as the manifest records it; refused when no upgrade is in progress |
| `--part <part>` | `upgrade`: the one part this run takes, `shared`, `common/<project>`, `capabilities` or a service folder's last name; without it, the run takes every part, a conflict stopping it |
| `--verbose` | writes debug-level structured logs (including `git` and `dotnet` timings) to `.dotskit/logs/` without printing debug noise to the console |

Inside a solution, `dotskit` writes structured JSON Lines logs (`Information` and above, including all terminal
output, phase boundaries, and exceptions) to `.dotskit/logs/dotskit-*.jsonl` (automatically excluded via
`.git/info/exclude` and rotated to keep the last 20 runs). Set `DOTSKIT_LOG=trace|debug|info|warn|error|off`
(or pass `--verbose` for `debug`) to adjust verbosity or disable file logging.

`DOTSKIT_TEMPLATE_PACKAGES=<folder>` installs the template's package from a folder of nupkg files instead of
nuget.org: for an offline machine or a build not published yet. The folder must hold
`SawKing.DotsKit.Template.<version>.nupkg` of the version a command needs; releases before nuget.org still
come from their tags on GitHub, and `DOTSKIT_TEMPLATE_SOURCE` still stands the sources folder in for a version.

## The template: parameters

The flags of `dotnet new dotskit`, which `dotskit new` takes as they are, in short or long form, in any
case: `-S`, `--storage`, `--STORAGE`, `--api-gateway`.

| Parameter | Default | What it does |
|---|---|---|
| `-N`, `--namespace-root` | `MyCompany` | Organization name, the root namespace. May be dotted. |
| `-P`, `--product-name` | `Product` | Product name. May be dotted. |
| `-S`, `--service` | `Service` | Service name. May be dotted. |
| `--solution` | `false` | Generates the solution: `Common` projects, `All.sln` and the root files, with the first service. Without it, only the service folder, into a solution already there. `-M false` of earlier versions still means the same. |
| `--database` | `postgres` | [Database](../architecture/persistence.md#sql-server): `postgres` or `mssql` (SQL Server). One value for the solution: pass it with `--solution` and to every service. |
| `-H`, `--hangfire` | `true` | [Background jobs](../features/background-jobs.md) on Hangfire. Per service, also without `--solution`. |
| `--messaging` | `none` | [Message bus](../features/messaging.md): `rabbitmq:outbox` or `rabbitmq:direct`. Per service. |
| `-I`, `--infisical` | `false` | [Secrets from Infisical](../features/secrets.md). |
| `--vault` | `false` | [Secrets from HashiCorp Vault](../features/secrets.md#hashicorp-vault). |
| `--diff-api` | `false` | [API contract diff](../features/api-diff.md) on pull requests. |
| `--github-cicd` | `false` | [CI on GitHub Actions](../features/ci.md): build, tests on real servers, coverage on demand, secret scan. With `--solution`: the workflows cover every service in `All.sln`. |
| `-FF`, `--feature-flags` | `false` | [Feature flags](../features/feature-flags.md). |
| `--hierarchy-rules` | `false` | [Access rules over a tenant tree](../features/hierarchy-rules.md). |
| `--storage` | `false` | [Object storage](../features/object-storage.md), S3-compatible. |
| `-CH`, `--clickhouse` | `false` | [ClickHouse](../features/clickhouse.md): connections, schema check, readiness. |
| `--mongodb` | `false` | [MongoDB](../features/mongodb.md) beside the main database: the client, the service's database, readiness. |
| `--notify` | none | Channels of [notifications](../features/notifications.md): `email` - through SMTP or Graph API, with a sandbox outside Production; with `--messaging` other services ask for it by a bus command. |
| `--test-framework` | `nunit` | Test framework of the service's tests, `nunit` or `xunit` (v3); per service. `Common`'s own tests stay on NUnit. See [testing](../architecture/testing.md). |
| `--audit` | `false` | [Audit journal](../features/audit.md) of entity changes; takes effect only with `--messaging rabbitmq:outbox`; without it the generation says it was not applied. |
| `--code-style` | `false` | Writes the template's [`.editorconfig`](../architecture/code-style.md) into the solution's root, every rule at `suggestion`: the style `dotskit` formats the code it brings on an upgrade by. The file is the team's to edit, and raising a rule to `warning` makes a build fail on it. With `--solution`; a solution that had a `.editorconfig` of its own takes ours as a git conflict. |
| `--api-gateway` | `false` | An [API gateway](../features/api-gateway.md) on YARP in place of a service. Without `--solution` only; with it the generation says it was not applied. |
| `--deploy` | `compose` | [Deployment files](../operations/deployment.md): `compose`, `k8s` or `none`. One value for the solution: pass the same to every service generated later. |
| `--agent` | `claude` | [Rules and skills for an AI agent](agents.md): `claude`, `opencode` or `none`. With `--solution`. |
| `--http-port` | free port | Port in `launchSettings.json` and on the host under compose; without it, a free port from 5000-5999 on the generating machine, so services generated one after another do not share a port. |

`-I`, `--vault`, `--diff-api`, `--hierarchy-rules`, `--audit`, `--code-style` and `--notify` add files to
`Common` or the solution's root, and
`--feature-flags` adds the `Framework.FeatureFlags` module to `src/framework`; they are chosen once for the
solution with `--solution`. `--mongodb`, `--clickhouse`, `--storage`, `-H` and `--messaging` add a project to
`src/capabilities`; a service that needs one later is added with [`dotskit new`](tool.md), which brings the
project and its files. Pass the flags again to each service that should use them: they change the service's
code too, and the service then wires what `Common` and `src/capabilities` have. A service generated without
them leaves them out.

## Where each table comes from

- The commands of `dotskit` and the story of each: [the dotskit tool](tool.md).
- The story of generating a solution, dotted names, running locally: [generating a solution](template.md).
