# ADR-008: No AI attribution in a commit — anywhere, ever

**Status:** Accepted, 2026-11-07; the boundary of 2026-12-08 is in "How the risk is held"

**Author:** Vladimir Savkin, the creator of DotNetSolutionKit

## Context

The project is written with an AI model as a tool, and [Working with AI agents](../getting-started/agents.md)
states the rule: there is no attribution and no co-authorship of the model in the commits or in the files.
The model is a high-level compiler and generator; neither an operating system nor a compiler is named as a
co-author, and the model is in the same role.

On 2026-10-28 the rule was broken in public: five pull requests of the 2.8 line (#123–#127) were
squash-merged through the GitHub web interface, the messages carried `Co-Authored-By: Claude Opus 5.5` and
`Claude-Session:` trailers from the branches, and GitHub showed "Vovanda and claude authored" on the history
pages of dev and master, next to the release commits.

## Decision

No commit of the project — in any branch, in any repository of it — carries attribution of an AI model:
no `Co-Authored-By`, no session links, no "generated with" lines, in the message or in the trailers.

A pull request that adds such a commit does not pass review: the review checks the messages of the branch
before anything else, and attribution is a blocking finding, however small the pull request is. A branch is
checked before a squash-merge through the web interface too, because the merge copies the trailers of the
source branch into the commit it creates, and no hook runs there.

## How the risk is held

The agent that writes the commits works under a skill that forbids attribution in the message and checks
the final text before every commit and push. A `commit-msg` hook in the repository greps the message for
attribution markers — co-author lines, session links, the names of models and agents — and rejects the
commit. The two hold what a person controls; the review gate above holds the one place they do not reach,
a squash-merge through the web interface.

### The history is broken too, and the same way: by an agent, through a button

On 2026-12-08 the rule of a clean history was broken in a way this ADR did not name. Four pull requests
(#281, #283, #284, #280) were merged through the web interface with the only method the repository
allows — *Rebase and merge* — and twenty commits landed on `dev` recreated by the rebase: new SHA, no
signature, and no CI run of their own. Every report of that day called the branch green, because the diff
was the same and every check that ran had run on commits that no longer existed.

The cause is structural, not a lapse of attention. `dev` is protected by a ruleset whose pull request rule
must name at least one merge method; squash is off repository-wide, and `required_linear_history` refuses a
merge commit. Rebase is what is left, and it is the one method that destroys the identity of the commits
that were checked. A rule cannot forbid it, and a check on a pull request cannot see it — the loss happens
when the button is pressed, after the checks have passed.

### The boundary: trunk

The line of truth moves to `trunk`. It is written only by `promote.yml`, as a fast-forward from `dev`, and
a fast-forward moves the branch and leaves every commit as it was: its signature and the runs that passed on
it stay with it. Nothing else writes to it, and no button reaches it.

`dev` becomes the buffer. Work lands there first, and its history above `trunk` may be rewritten — that is
what a buffer is for, and it is the price worth paying: a mistake there costs a branch, not the published
line. A state is taken from `trunk` when a release is due and carried to `master` by `promote`, as a
fast-forward, followed by the tag that fixes the release.

What this asks of a person: nothing new. Merge a pull request into `dev` however the interface allows; when
`dev` is to become the truth, `promote` moves `trunk` onto it, and the commits that arrive are the ones it
had. What it forbids: nothing that used to be allowed on `dev`, because a rewritten `dev` is repaired by
recreating it from `trunk`, and the commits above `trunk` carry no promise.

The rewrite of 2026-11-07 below and this one are the same failure seen twice: a person's hand on a button
in the web interface, where no hook runs. The first cost the messages; the second cost the signatures. The
boundary is the answer to the second, as the hook is to the first.

If attribution slips through into a shared branch anyway, it is not left standing: the branch is rewritten
to remove it, and every commit above the rewritten one is rebased and loses its hash. What pointed at the
old hashes rots — the packages on nuget.org lose their source link, links in issues and notes stop
resolving. That damage is exactly why slipping attribution through is unacceptable: one carelessly merged
pull request costs the history of the whole line.

The five attributed commits of 2026-10-28 are the first application of this decision: before the release of
2.9, dev and master are rewritten once, the trailers are removed from the five messages, every tree, author
and date stays as it was, both branches and the tag v2.8.0 are force-pushed, and this ADR is the public
record of why. The rewrite is a one-time repair, not a precedent: from here the history of dev and master
is append-only again — because the gate above keeps attribution out, not because a repair is cheap.

## Alternatives considered

- Leave the five commits. The rule is broken in public on the first page of the history, next to the
  release commits.
- Revert them. A revert adds commits on top; the attributed ones stay and keep showing.
- Accept attribution as the norm. It contradicts the role the model holds in this project — a tool, not an
  author — and advertises on every page of the history what the project does not believe.

## Cost

The packages 2.8.x on nuget.org carry the repository commit of the old history: their source link opens a
commit that no longer exists. GitHub keeps the old commits on the pages of their pull requests. The price
is the cost of the mistake of 2026-10-28, it is paid once, and the gate exists so it is not paid again.
