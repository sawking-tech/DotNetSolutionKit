# dotskit

`dotskit` is the command-line tool of DotNetSolutionKit. It generates a solution with the template, adds
services to it and flags to its services, and keeps what the team changed: where the team and the template
changed the same file, it merges the two the way git merges branches.

The template works without the tool, as [generating a solution](template.md) describes. The
tool adds what one run of `dotnet new` cannot do: add a flag to a service that has its folder already,
update a file the team has changed, and record in the solution what it was generated from.

## Install

```bash
dotnet tool install -g SawKing.DotsKit.Tool
```

The tool is published from version 2.8. dotskit X.Y.Z generates with the template X.Y.Z: it installs the
package `SawKing.DotsKit.Template` of its own version into a hive of its own, and the template installed
by `dotnet new install` is left as it is.

## Commands

```bash
# in an empty folder: a solution with its first service
dotskit new -N MyCompany -P MyProduct -S Orders

# in the solution: one more service, with the solution's names, database and deployment
dotskit new -S Billing --storage true

# in the solution: a flag for a service it has
dotskit new -S Orders --mongodb true

# in a solution made without dotskit: describe it in its manifest
dotskit init

# in a solution: bring it to the tool's version of the template
dotskit upgrade
```

`dotskit new` reads from the folder whether to make a solution or to add to one: it looks for
`src/services/*.All.sln` in the folder and its parents. `--solution` is not needed and changes nothing.

The template's parameters are passed as they are, in short or long form, in any case: `-S`, `--storage`,
`--storage`, `--api-gateway`. See the [parameters](template.md#parameters).

## The steps of a command

1. Checks the folder. A new solution goes into an empty folder, or beside files a git repository holds with a
   clean working tree - the files committed by the team itself, for the merge there is git's job and the tool
   never commits for the team. A solution to add to needs `.dotskit/manifest.json` of the tool's version and a
   clean working tree.
   One command runs in a solution at a time: a second one, started while the first works, says so and changes
   nothing; the lock goes with the process that holds it, even a killed one.
2. Generates in a temporary folder what the template gives for the solution before the command (the base)
   and after it.
3. Compares the base, the new template output and the solution file by file, and shows the plan: every
   file with what happens to it and why, and the projects added to `All.sln` or removed from it.
4. Asks before writing. `--yes` writes without asking. A tree that was clean at the start is written only while it
   is clean at the same commit; under `--allow-dirty`, only while its files are as the command found them. A file
   saved or a commit made while the plan is built or waits for a yes stops the write, and nothing is written.
5. Writes the files. Each new content goes beside its file first, then the files are swapped in with the
   originals kept aside. An error or Ctrl+C before the write is done puts the originals back; a file the disk
   refuses to put back is named in the error, with its original beside it as `*.dotskit-old`, and a new file it
   refuses to remove is named to delete. In the merge by git, git then takes back the rest of the run,
   [below](#merged-by-git). After a write that is done, an original the disk refuses to remove, as one another
   process holds, stays beside its file. A process killed while writing leaves `*.dotskit-new` and
   `*.dotskit-old` files beside the solution's. `git status` shows what is left, and the next command refuses
   the unclean tree until it is cleaned up with git.
6. Builds `All.sln`.

An upgrade a part at a time commits each part that is written and builds, and goes on with the next. A part whose
build fails stops the run in a state of its own, `pausedOnGate` in the manifest: nothing is taken back, since the
place the run reached is the work a person needs. Fix the build, commit what the fix needs - commits between
stages are legal history, and a moved `HEAD` is no error - then `dotskit upgrade --continue`. It checks that no
merge is left open and that the build passes now, and takes the part again over what the tree holds. A build that
still fails leaves the pause where it was, for another attempt.

A part whose merge leaves conflicts stops the run as well, and the manifest records the files it left unmerged
under `inConflict`. The run after the resolution opens by saying what is left of that set - "3 of 10 file(s) in
conflict resolved, 7 still to resolve" - and names each file still unmerged, so the work is measured instead of
being guessed from a count that starts over.

What happens to a file the plan names:

| In the plan | When | What is written |
|---|---|---|
| `Add` | the template adds a file the solution does not have | the template's file |
| `Update` | the team did not change the file | the template's new file, with the line endings of the solution's |
| `Delete` | the template removed a file the team did not change | the file is deleted |

What a file the team changed becomes is git's to merge, [below](#merged-by-git).

A file of the solution its git ignores, a local `appsettings.Secrets.json` among them, is never written. A new file the template adds that the solution's git would ignore, as the secrets file of a new service,
is written beside the merge, and `git merge --abort` puts it back too, as git does not know it. A committed symbolic link is carried as a link and never read, like a
binary file, and a path that leads outside the solution through a linked folder is refused before anything is
written: what a link points at never gets into a merged file, and no file of the template is written through it.

`All.sln` is changed by `dotnet sln`, project by project, and never merged as text: `dotnet sln add` gives
a project a new GUID each time. Its projects are merged the way a file's lines are: a project the template added
joins it, one the template removed leaves it unless the team added it, and one the team took out stays out.

### Merged by git

In a solution there already, at the root of its git repository, `dotskit new` and `dotskit upgrade` merge by
git, the same three-way merge:

- the branch `dotskit/template` holds what the template gave the solution, a commit per version. git knows the
  base when the branch's last commit has the base's files and the working branch has that commit in its history;
  otherwise, as the first time or on another branch, the base is committed there and adopted by the working
  branch the way `git merge -s ours` would: a merge commit of the branch's own tree with the base as its second
  parent, made by `git commit-tree` and `git update-ref`. The solution's files stay as they are, and git knows the
  base from then on. No commit hook of the team runs in a run (pre-commit, prepare-commit-msg, commit-msg,
  pre-merge-commit, post-merge); hooks of refs and the index, as reference-transaction, run as git runs them. The
  commits dotskit makes are not signed.
  `git merge --abort` leaves this commit, it changes no file. The merge does not start over a tree changed after
  the command started, as a file saved while the plan waited for a yes. When a later step fails, the command runs
  `git reset --hard` to the commit it started from and puts the branch back: this takes back the merge, this
  commit and every tracked file the run changed, and leaves the files git does not track. A tracked file changed
  by hand while the merge runs is taken back with them. When git refuses, as over an `index.lock` left by a git
  that was stopped, the error names the commands that do it by hand;
- the command commits the template's new output there and runs `git merge --no-ff --no-commit dotskit/template`.
  git takes the template's changes and the team's, follows the files the template moved, and marks the lines
  both changed for the IDE or `git mergetool`: `<<<<<<< solution`, `=======`, `>>>>>>> template`. The IDE reads
  the base from the index and shows its panes. A file both sides added has no base - the version the solution is
  upgraded from did not have it - and the base must be a state the file really was in: 'take the base' must give a
  working file, so it is never a computed intersection of the two sides, which never existed and would break a code
  file. The index is given the solution's own side as the base: the result starts as the solution's (no changes on
  the left), and the template's side shows as the one change that overwrites it (on the right). Resolving is a
  binary choice - approve the proposal and take the template's side, 'accept both' does the same, or keep the
  solution's file; an upgrade a release at a time, `--to` through the release that introduced the file, gives it a
  real base and no conflict of this kind. The merge stays uncommitted: look at
  it, commit it, or undo it with `git merge --abort`;
- `--conflict-style zdiff3` marks each conflict with its base too, as zdiff3 writes it (`||||||| base`): for
  an IDE or a reader that takes the base from the file, not the index. Plain is the default;
- the plan shows the template's own changes: a file it adds, changes or removes;
- what the solution's git ignores, by any of its `.gitignore` files, a local secret among them, and `All.sln`
  are never in the branch; the manifest and `All.sln` the command writes join the merge, so `git merge --abort`
  puts them back too;
- `--force` merges with `-X theirs`: a line both changed takes the template's, and the plan names each file where
  the team's lines gave way; a file one side removed and the other changed follows the template too - removed where
  the template removed it, the template's version where the team removed it - and the plan names it with them. The
  flag stops at a file whose registry entry has `allowForce: false` (see the section on
  `.dotskit/protected-files.json` below): that file keeps its conflict, and the plan prints the reason it is on the
  list;
- a file both changed is merged by a merge driver of dotskit, given to this one merge only: the base, the team's
  file and the template's are first brought to one finish - no byte order mark, no spaces or tabs at the ends of
  lines, one line end at the end - so a difference in finish alone, which git would count on every line, conflicts
  with nothing. Nothing of the content moves: the indentation, the spacing and the line ends of each side stay as
  they were, a solution file keeps its byte order mark, and the merged file keeps the line ends of the team's. This
  is not the code layout; that is the step below. A line break of two spaces at the end of a Markdown line is lost
  in a file both changed: write it as a backslash. A file with a merge of its own in `.gitattributes`, as one of
  Git LFS, keeps it;
- before the merge, the template's side of every C# file both sides changed is laid out by the team's style. The
  two `.editorconfig` files are merged, the solution's root one last, so a rule both name is the team's; a solution
  without the file gets the template's rules alone, and its own files, the `.editorconfig` among them, are never
  written. Two passes apply the merged file to a copy of the template's output: `whitespace` for the bytes and the layout,
  `style` for every code-style rule the file names - the braces, the usings, the namespace, the blank lines, an
  expression body. The merged file raises the layout rules to `warning`, the threshold the formatter applies by
  default: a rule left at `suggestion` is reported and not applied, and the two sides of the merge would disagree
  on the layout the union exists to settle. A rule the team states at `warning` or `error` keeps its level. The
  file then differs from the team's by what the template changed in the code. A formatter that cannot run leaves
  the merge as it was in 2.9, by bytes alone.

```
template/.editorconfig   ┐
                         ├─►  merged, the team's rules last and winning
solution/.editorconfig   ┘         │
                                   ├─►  dotnet format whitespace              the bytes and the layout
                                   └─►  dotnet format style                   every code-style rule the file names
                                        on a copy of the template's output, the layout rules raised to warning
```

`whitespace` alone applies no code-style rule, so a team that writes braces or usings otherwise still sees those
lines conflict. Formatting the whole solution is the step after this
one, not a choice: code a team left outside its own style would move into it everywhere at once, and the tool would
then have to pass over every file on every upgrade to keep the tree one style.

What git then shows: `git log dotskit/template` - what each version of the template gave the solution;
`git diff dotskit/template HEAD`, once the merge is committed - the team's own changes over the template of its
version, and nothing else.

`--allow-dirty` runs the merge on a working tree with uncommitted changes: the changes, untracked files among
them, are committed by plumbing beside the run - no hook, no checkout - so they take part in the merge as any
committed side: a conflict of yours with the template is marked like any other, and the commit of the merge has
them as its parent. A run that fails before the merge stands puts them back uncommitted with
`git reset --mixed`; `--force` refuses the flag, as it needs the team's lines committed.

### The git commands dotskit runs

Every git command the tool runs, by what it does to the solution's repository. The tool needs git 2.35 or newer:
`--conflict-style zdiff3` uses zdiff3, which 2.35 brought. A list of paths goes to git in
a file (`--pathspec-from-file`), never on the command line, so a solution of any size fits.

| Does to the repository | Command | What for |
|---|---|---|
| nothing, reads | `git status --porcelain` | a clean working tree before writing |
| | `git rev-parse --show-prefix` | whether the solution is at the root of its repository, for the merge by git |
| | `git ls-files -v` | files marked `assume-unchanged` or `skip-worktree`: git hides their local changes from `git status`, and a rollback would lose them, so the command is refused |
| | `git rev-parse` (`HEAD`, `--absolute-git-dir`, `MERGE_HEAD`, the branch, a commit's tree) | where the solution and the branch stand |
| | `git merge-base --is-ancestor` | whether the working branch has the branch's last commit |
| | `git config --path --get core.attributesFile` | the user's global attributes, kept under the merge driver's |
| | `git config user.name`, `git config user.email` | whether git knows the committer: the mechanical commits keep the team's identity when it does; when it does not, as on a fresh runner, they are made as dotskit |
| | `git ls-files --others --ignored --exclude-standard` | the files the solution's git ignores, never written |
| | `git diff --name-only --diff-filter=U` | the files left in conflict |
| | `git ls-files -u` | the sides of each conflict: one with no side of the solution's, whose template change is the style alone, is resolved as removed; one with no side of the template's, under `--force`, is resolved with the template's removal; one with no base, added by both sides, gains the solution's side as its base; the files of the repair take the template's side only where the template has one, so a file it removed conflicts instead |
| | `git update-index --index-info` | the solution's side as the base of a file both sides added, so the IDE opens it with its merge view |
| | `git diff --no-index -M` | the files the template moved, between two of its outputs outside the repository |
| | `git init` in a folder of the tool's own, `git check-ignore --no-index --stdin` | the paths `.dotskitignore` holds, matched by git's own rules: each file goes into that folder in the shape of a `.gitignore`, at the depth it sits in, so git itself applies the subtree of a folder, a deeper file over a higher one and the numbering of the lines; the repository is empty, so neither the solution's `.gitignore` nor its config reaches the match, and a solution outside git reads its rules the same way |
| | `git merge-file -p [--zdiff3]`, again with `--theirs` under `--force` | a file merged by the merge driver, on copies of the three sides; `--zdiff3` only with `--conflict-style zdiff3`; under `--force` the first run counts the conflicts the second decides, for the report of the files the team's lines gave way in |
| | `git ls-remote --tags` | the releases of the template, for `init` on a solution that does not say its version |
| writes objects only, through an index of its own | `git add -A`, `git rm --cached`, `git ls-files`, `git write-tree`, `git commit-tree` | a commit of the template's output; the solution's index and files are not touched |
| moves the branch `dotskit/template` | `git update-ref refs/heads/dotskit/template` | the commit of the template's new output on the branch, only from the tip read before |
| commits on the working branch, files unchanged | `git commit-tree -p HEAD -p <base>`, `git update-ref HEAD` | the base adopted, the first time or on another branch, with no commit hook of the team |
| commits on the working branch, files unchanged | `git add -A`, `git write-tree`, `git commit-tree -p HEAD`, `git update-ref HEAD` | `--allow-dirty`: the uncommitted changes taken into the merge, the index theirs |
| commits on the working branch, the merge of a part | `git add -A`, `git write-tree`, `git commit-tree -p HEAD -p MERGE_HEAD`, `git update-ref HEAD` | an upgrade a part at a time: each part written and built is committed with the merge as its second parent, so the next part merges over it |
| merges into the working tree, uncommitted | `git -c core.attributesFile=… -c merge.dotskit.driver=… [-c merge.conflictstyle=zdiff3] merge --no-ff --no-commit dotskit/template`, with `-X theirs` under `--force` | the template's change merged with the team's, by the merge driver `dotskit merge-driver` given to this one merge; `merge.conflictstyle=zdiff3` only with `--conflict-style zdiff3`; under `--force` the driver names through `DOTSKIT_TAKEN_REPORT` each file whose conflict took the template's lines, and the plan lists them |
| stages | `git add`, `git add -f` for a rules file the solution's git hides | the manifest, `All.sln` and the files the repair changed join the merge, and so does every rules file the tool rewrote; under `--force`, `git checkout --theirs` with it resolves a file the solution removed, the template changed, with the template's version |
| removes from the tree and the index | `git rm -f` | a file the team removed that the template only restyled - line ends, spaces, a byte order mark - stays removed instead of conflicting; under `--force`, a file the team changed that the template removed goes with the template |
| undoes a run that failed | `git reset --hard`, `git update-ref` (or `-d`); `git reset --mixed` after an `--allow-dirty` commit; `git rev-parse --git-path index.lock` when git refuses | the working branch, its tracked files and the branch `dotskit/template` back where they were before the run; the uncommitted changes uncommitted again |

Except the part an upgrade commits before the next, the tool never commits the merge, never pushes and never
checks out a branch: the merge is the team's to look at, commit or undo.

## Manifest

`.dotskit/manifest.json` records what the solution was generated from: the template's version, the
arguments of the solution and the arguments of each service. Commit it with the solution: every later
command rebuilds the base from it.

The manifest keeps a port for each service: when `--http-port` is not given, a port is picked once and
written into the manifest, and a service keeps its port when a later command adds a flag to it. The tool
names the first port from 5000 that no service of the solution has; `dotnet new` alone leaves the pick to
the template.

A flag with a part in `Common` or the root, such as `--storage`, becomes the solution's when any of its
services has it. The solution's names, `--database`, `--deploy`, `--test-framework`, `--agent` and
`--github-cicd` are set by the first command. A later command takes them from the manifest; a command that
gives one of them another value is refused.

`Infisical` and `Vault` are infrastructure of the whole solution: a service added by `dotskit new` gets the
solution's configuration store even when the command does not repeat its flag. Capabilities of one service, such as
`Storage`, `ClickHouse` or `MongoDB`, are not copied from another service.

The template writes the manifest itself when it generates a solution: since 2.9 a solution made by `dotnet new`
alone carries `.dotskit/manifest.json` from generation, and `dotskit new` and `dotskit upgrade` work from it
without `dotskit init`. A service generated into the solution afterwards is not in it - the template writes
the manifest only with `--solution`; `dotskit init` takes the service in, read from its files.

## What an upgrade leaves alone: `.dotskitignore`

A team that changed a file of the template may want an upgrade to keep its hands off it. A file named
`.dotskitignore` says so, beside the manifest at the solution's root and in any folder below it. The template does
not write it, so no merge brings it, and it is the team's to edit.

```
# The rules of a path are gitignore's: a file or a pattern, a deeper rule over a higher one,
# a later line over an earlier one, and ! cancels a rule.
src/common/ST.Demo.Common.Infrastructure/Persistence/MigrationLock.cs
src/services/ST.Demo.Orders/ST.Demo.Orders.Infrastructure/**@2.9
```

A file in a folder acts on the subtree of that folder, and the rules are written from the folder the file sits
in, as a `.gitignore` is: `src/common/X/.dotskitignore` with the line `*.cs` holds every C# file under
`src/common/X`, and holds nothing outside it. A deeper file overrides a higher one, so the rule in `src/common/X`
can bring back a file the root's file holds. A rule with no pin holds its path for good: the upgrade writes no
file of it, and neither adds nor removes one. A file the template adds under a held pattern stays out too, so a
rule on a path the solution does not have yet keeps it absent.

`@` and a version pin the rule. An upgrade below the pin's line leaves the path alone; the upgrade that passes
it spends the pin, and the path goes into the usual merge. `@2.9` holds through 2.9.x and lets 2.10.0 through;
`@2` holds through 2.x and lets 3.0.0 through. `@major` holds through the major the solution is on, and the next
major spends it: the tool then comments the line out and writes the next one, for the team to confirm.

After an upgrade the tool reviews the pins it spent and writes each back in one of three ways. A pin whose paths
became the template's own is commented out, with the reason on the line. A pin whose paths still differ is
renewed and stays live, so the rule holds the path another round. A pin of the whole major is moved by the tool
itself: the old line is commented out with the reason, and the next pin, of the line the solution has moved to,
is written under it commented out, for the team to uncomment. The report names each rule by its file and its
line, and the change joins the merge like any other file, so it reaches the team's review and `git merge --abort`
puts it back.

Matching is git's own: every file of the rules goes to `git check-ignore` in a repository of the tool's own, in
the shape of a `.gitignore` at the depth it sits in. The same syntax as `.gitignore` holds - the exclusion of a
folder not re-entered by a rule on a file inside it included - and a solution outside git reads its rules the
same way.

A held file is the team's from then on. The upgrade writes no line of it, so a file of an older template that a
newer one no longer fits - a `Program.cs` of 2.9 in a solution of 3.0 - stops building until the team brings it
up by hand, and the build says which file. The repair of the usings the template's moves ask for leaves a held
file alone too: no using of it is rewritten on the team's behalf.

## The files a merge reaches further from: `.dotskit/protected-files.json`

Some files act on more than the path they sit at. `Directory.Build.props` sets a property for every project below
the root, `src/Directory.Packages.props` names every package version of the solution, a root `.editorconfig`
states the style of every file. A merge that takes one of them badly breaks code the template never wrote, and
the errors appear far from the file that caused them.

The template ships `.dotskit/protected-files.json`, which says what the tool knows about each such file:

```json
{
  "schemaVersion": 1,
  "files": [
    {
      "pattern": "Directory.Build.props",
      "class": "composable",
      "gate": true,
      "allowForce": false,
      "rationale": "MSBuild reads it upward from every project below the root, including projects this template did not write."
    }
  ]
}
```

- `pattern` is a path or a mask, matched from the solution's root by the rules of `.gitignore`.
- `class` is the kind of influence: `composable`, `cascading`, `structural-aggregator`, `mergeable`, `atomic` or
  `opaque`. A class the tool does not know is read as `opaque`.
- `gate` says the stage that touches the file ends with a check before the next one.
- `allowForce` says whether `--force` may take the file whole on the template's side.
- `rationale` says why the file is on the list; the plan prints it beside the file.

The plan names every registered file an upgrade touches, with its kind and its reason, before anything is written:

```
  wide      Directory.Build.props: composable, checked, --force stops here - MSBuild reads it upward from every project below the root...
```

The registry is read from the template's own output, which no merge writes: the facts are always those of the
version the tool installs. A team adds hubs of its own in `.dotskit/protected-files.local.json`, in the same
shape; an entry there under a pattern the template names replaces it, and a pattern of the team's own goes after
the template's. The two files are read as one list, so a team's mask that shadows the template's wins as a later
line does in `.gitignore`.

A path the registry does not name is an ordinary file. The template's CI checks that every file it ships with a
wide blast radius has an entry (`scripts/check-protected-files.py`), so a file added without one is caught before
a solution meets it.

How `--force` stops at such a file: the merge is given a rule of its own for each of them, in the attributes file of
this one run, so the merge driver starts without the flag that takes the template's side. A file both sides changed
keeps its conflict and the team's text. A file one side removed and the other changed keeps its conflict as well -
git leaves the template's side in the tree, so a person sees what lies at stake. The repair that settles a file
whose team change is using lines alone does not run on a protected file either; its conflict stays for a person.
No other file changes its behaviour: `--force` takes the template's side everywhere else, as it always did.

An upgrade goes a part at a time, and every changed path belongs to a part. The shape of the tree names most of
them: a project is a part, named by its folder from the root (`common/ST.Demo.Common`, `framework/ST.Demo.Framework.Auth`,
`capabilities/<the capability>`), a service folder is one part holding its projects, and files beside the projects of
a folder - `src/Directory.Packages.props` among them - go with that folder. A folder the template adds is read the
same way, with no list of names anywhere. A path the tree does
not place - `src/Directory.Packages.props`, a file of `src/package-versions` - belongs to the shared part only
when the registry names it. A path neither the tree nor the registry places stops the run, with the path in the
message: the engine will not merge a file whose reach it cannot state, and the entry that would let it go is a
line in the registry.

## A solution made without dotskit

`dotskit new` works from the manifest. The template has written it at generation since 2.9; a solution of an
earlier version, or assembled from the template's files by hand, has none, and `dotskit init` writes it: it
reads the solution, checks the reading and writes `.dotskit/manifest.json`, and nothing else, after a yes.

What it reads:

- the version of the template from `DotNetSolutionKitVersion` in `Directory.Build.props`, there since 2.7.0;
- the names from `src/services/*.All.sln`; where a dot can belong to either name (`ST.Corp.Demo`), from the
  image names of `deploy/build-images.sh`, or from `-N` and `-P` given to the command;
- the database, the deployment, the test framework and the agent by the files only one choice generates;
- the flags of `Common` and the root by the files each flag adds;
- each service under `src/services` with its own API project: its flags by the sections of its
  `appsettings.json` and the lines only a flag writes, its port by `launchSettings.json`.

The check: `init` generates the solution again by what it read, with that version of the template, and
compares it with the folder - "412 of 420 files of the template reproduced; these differ: ...". A file that
differs is a change of the team or a wrong reading; the report lists it so a person can tell which before
anything relies on the manifest. Files the team added are not counted, and `All.sln` is compared by its
projects. The check installs the template of that version from nuget.org.

| The folder | What `init` does |
|---|---|
| empty | writes nothing, and names `dotskit new -N <Company> -P <Product> -S <Service>` |
| no `src/services/*.All.sln` | writes nothing: not a solution of DotNetSolutionKit |
| a solution of 2.7 or later, no manifest | reads it, checks it, shows the manifest and the report, writes it after a yes |
| a solution before 2.7, from 1.0.0, which does not say its version | with `Common`, checks it against the last patch of each minor before 2.7, side by side, from the tags of the repository, shows the share of the template's files each reproduces, writes nothing, and names the closest: `dotskit init --template-version <it>`, or, when it is 1.0.0, `2.0.0`, to bring the code to by hand first ([upgrading](upgrading.md#a-solution-of-v1)); without `Common`, asks for the version; with the version given, the check shows how well it reproduces the solution, generated from nuget.org or, before 2.6.1, from its tag on GitHub |
| generated from the template's sources (version `source`) | writes nothing, and asks for the release it came from with `--template-version` |
| newer than the tool | writes nothing, and names `dotnet tool update -g SawKing.DotsKit.Tool` |
| of an earlier major version than the tool, other than the last release of the previous one | writes nothing, and names the tool of the solution's major |
| a service of another version than the solution | writes nothing, names the service and its version, and asks for the version to describe the solution by with `--template-version`; with it, the check shows what differs |
| with a manifest that lists every service | writes nothing: "the manifest is current: 2.8.0, services Orders, Billing" |
| with a manifest, and a service under `src/services` it does not list | adds the service, read from its files, after the same check - the template writes the manifest only with `--solution`, so a service generated into the solution arrives like this |
| services, but no `Common` | writes the manifest without the check and says so: the database and the flags read from `Common` are the template's defaults; `dotskit new` takes `Common` for removed by the team and does not add it back |
| uncommitted changes in git | runs: it writes only `.dotskit/` |

## Options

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

`DOTSKIT_TRACE=1` prints every `dotnet` and `git` call of a command with its time to stderr: what a slow
command spends its time on.

`DOTSKIT_TEMPLATE_PACKAGES=<folder>` installs the template's package from a folder of nupkg files instead of
nuget.org: for an offline machine or a build not published yet. The folder must hold
`SawKing.DotsKit.Template.<version>.nupkg` of the version a command needs; releases before nuget.org still
come from their tags on GitHub, and `DOTSKIT_TEMPLATE_SOURCE` still stands the sources folder in for a version.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | written, and the solution builds; with `--no-build`, written |
| `1` | refused or failed, with the reason on one line; nothing was written because the answer was not yes; or written, and the build fails or was cancelled |
| `2` | written with conflicts: resolve them, commit; an upgrade goes on from where it stopped, `dotskit upgrade --continue` |

## Limits of this version

- `dotskit new` works in a solution with a manifest: made by `dotskit`, or described by `dotskit init`.
- `dotskit new` needs a manifest of the tool's version: a solution of an earlier version is brought to it by
  `dotskit upgrade` first.
- The merge needs the solution at the root of its git repository. A solution in a folder of a larger
  repository is refused before the plan: move it to its own repository. The clean working tree is checked over
  the whole repository.
