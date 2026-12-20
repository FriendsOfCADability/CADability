# CADability — Project Instructions

## Releasing a new version to NuGet

The packages on nuget.org are published by `.github/workflows/nuget.yml`. The
workflow packs `CADability/CADability.csproj`,
`CADability.LegacyBinary/CADability.LegacyBinary.csproj` and
`CADability.Printing.Gdi/CADability.Printing.Gdi.csproj` **as they exist on the
ref the workflow runs from** — the tag name is never used as the version
number, so `CADability.csproj` is the single source of truth for what gets
published. `CADability.LegacyBinary` (the reader of the binary project files of
CADability 1.x) and `CADability.Printing.Gdi` (printing of layouts with GDI+)
have no version of their own: their csproj reads `<Version>` from
`CADability.csproj`, so all three packages always go out with the same number,
and `ThePackageHasTheVersionOfCADability` in `LegacyBinaryPackageTests` and
`PrintingGdiPackageTests` checks it. The assembly version (`<AssemblyVersion>` in
`CADability.csproj`, read by the other two the same way) is `X.0.0.0` and
changes only with a major version, so that applications on .NET Framework need
no new binding redirect for a minor or patch release; set it when the major
version changes. `CADability.Printing.Gdi` uses internals of the kernel and
therefore depends on exactly the same version of `CADability` (`[X.Y.Z]`).

1. **Bump the version.** Edit `<Version>` in `CADability/CADability.csproj`
   (near the top of the first `<PropertyGroup>`). Follow SemVer, and read it
   strictly: a minor bump means public API was **added**, a patch bump means
   existing behaviour was **fixed**. Do not reach for a minor bump merely
   because a fix changes results that callers can notice — every fix worth
   making does that, so by that reading a patch release could never exist.
   Say what moved in the release notes instead. Check whether the release
   really adds public surface before deciding: an `internal` type is not
   public API, whatever its members are declared as. Versions on nuget.org are
   immutable — a broken release cannot be replaced, only superseded by a
   higher version.
2. **Get that commit onto `master`.** The release is always cut from `master`,
   so merge the feature branch (or its pull request) first. Pre-releases and
   the maintenance releases of 1.x are the exceptions, see *Pre-releases* and
   *Maintenance of 1.x* below.
3. **Start the workflow.** Either trigger works and both do exactly the same
   thing:
   - push a tag: `git tag -a vX.Y.Z <commit> -m "Version X.Y.Z"` followed by
     `git push origin vX.Y.Z` (the `push: tags: ['v*']` trigger), or
   - start it by hand: Actions → *Publish NuGet Package* → *Run workflow* →
     branch `master` (the `workflow_dispatch` trigger).

   Use the manual trigger whenever the tag cannot be pushed (see below). It
   publishes the identical package, because the version comes from the csproj
   and not from the tag.
4. **Verify.** The *Push NuGet packages* step must log
   `Your package was pushed.` once for each package — do not infer success
   from a green run alone, because the push uses `--skip-duplicate` and
   therefore also succeeds quietly when the version is already on nuget.org.
   After that it takes a few minutes for nuget.org to validate and index the
   package, so
   `https://api.nuget.org/v3-flatcontainer/cadability/index.json` still returns
   404 for the fresh version for a while. That is expected and not a failure.

   The *Pack* step also produces a symbol package (`CADability.<version>.snupkg`,
   likewise for the other two packages) next to each `.nupkg`. Packages are
   made by `dotnet pack` only: no project sets `GeneratePackageOnBuild`, so an
   ordinary build or test run writes no package.
   `dotnet nuget push` uploads it along with the package without the workflow
   naming it, so the log shows one more upload per package. Symbols let
   consumers step into CADability sources from their own debugger, so if
   that upload ever stops happening, the release is incomplete even though the
   package itself is fine.
5. **Make sure the tag exists.** Every `1.1.x` release is tagged. If the
   release was started with `workflow_dispatch`, create and push the matching
   `vX.Y.Z` tag afterwards from a normal clone so the history keeps marking the
   released commits.
6. **Publish release notes. Every release gets them, without exception.**
   Create a GitHub release for the tag (Releases → *Draft a new release* →
   choose `vX.Y.Z`, title `CADability X.Y.Z`) whose text says what is new,
   which issues are fixed, what changed in behaviour, and whether consumers
   have to recompile (a public field turned into a property, for example, is
   a binary break that the notes must state prominently). The merged pull
   requests' descriptions and `TODO.md` are the sources. Write the notes
   while the changes are fresh, at the latest when the tag is pushed; a
   release without notes is not finished. Claude Code cloud sessions cannot
   create the GitHub release themselves, so they prepare the text as a
   Markdown file for the person doing the release.

### Pre-releases

A major version can go out as a pre-release before its branch is merged, so
that applications can try the migration against a real package (decided
2026-12-15 for 2.0). Everything above applies, with these differences:

- **Version:** the next version with a numbered suffix after a dot, e.g.
  `2.0.0-preview.1`, then `preview.2`. The dot keeps the order right
  (`preview.10` after `preview.9`). The other two packages take the suffix
  from `CADability.csproj` like the number. NuGet shows a pre-release only to
  those who ask for one, and floating versions such as `1.*` never pick it.
- **Ref:** start the workflow by hand on the branch of the major version
  (Actions → *Publish NuGet Package* → *Run workflow* → that branch) instead
  of `master`. Before that, the commit must be pushed and its CI green.
- **Tag and release:** tag the released commit `vX.Y.Z-preview.N` afterwards,
  as in step 5, so it stays reachable when the branch moves on. The GitHub
  release gets the title `CADability X.Y.Z-preview.N` and *Set as a
  pre-release* checked.
- **Release notes:** `RELEASE-NOTES-X.Y.Z-preview.N.md`, a snapshot of
  `RELEASE-NOTES-X.Y.Z.md` at the time of the pre-release with a note on top
  what a pre-release means. `RELEASE-NOTES-X.Y.Z.md` keeps growing for the
  final release; a later pre-release names what changed since the one before.
- **Immutable as well:** a broken pre-release is superseded by the next
  number, not replaced.

### Maintenance of 1.x

When 2.0.0 is released, 1.x gets patch releases for **six months**, and then
none at all, not even security fixes (decided 2026-12-19). The end date is
the release date of 2.0.0 plus six months; it is written into
`SECURITY.md` and the release notes of 2.0.0 when 2.0.0 is released. With
2.0.0 released on 19 December 2026 it is **19 June 2027**.

- **Branch:** `release/1.x`, created from `master` right before the 2.0 branch
  is merged. It gets the same protection as `master`. Its first commit adds
  `release/1.x` to the `push` branches of `.github/workflows/linux-ci.yml`;
  pull requests against it run the CI anyway.
- **What goes in:** fixes of wrong results, crashes, data loss and security
  problems, nothing else: no new features, no new or changed public API, no
  new `[Obsolete]` markers. A fix is made on `master` (2.x) first where it
  applies there too, and then ported to `release/1.x` with a pull request
  against that branch.
- **Version and release:** `1.11.x` patch releases. Start *Publish NuGet
  Package* by hand on `release/1.x`, tag `v1.11.x` afterwards, and write
  `RELEASE-NOTES-1.11.x.md` on that branch, as for any other release.
- **End:** after the end date no 1.x version is released any more, whatever
  is reported. `release/1.x` stays as it is, for reference; `SECURITY.md` on
  `master` then lists 1.x as no longer supported.

## Known limitation: tags cannot be pushed and branches cannot be deleted from Claude Code cloud sessions

Pushing to `refs/tags/*` from a Claude Code cloud session fails, while pushing
branches to the same repository with the same credentials works. Both annotated
and lightweight tags are affected. Deleting a remote branch
(`git push origin --delete <branch>`) fails the same way, while creating and
updating branches, including `git push --force-with-lease` on a branch of the
session, works. The symptom is:

```
error: RPC failed; HTTP 403 curl 22 The requested URL returned error: 403
send-pack: unexpected disconnect while reading sideband packet
fatal: the remote end hung up unexpectedly
Everything up-to-date
```

Two things make this easy to misread:

- git prints `Everything up-to-date` **after** the error. For a tag it **exits
  with status 0**, so a script or agent that only checks the exit code
  concludes the tag was pushed. Always verify with `git ls-remote --tags origin`.
  A branch deletion exited with status 1, but the output reads like success
  all the same; verify with `git ls-remote --heads origin <branch>`.
- The `unexpected disconnect` line looks like a transient network problem and
  invites retrying. It is not transient — the `HTTP 403` on the line above is
  the real cause, and retrying with backoff never succeeds.

This is not the outbound HTTPS proxy: its status endpoint records no denial for
`github.com` when the push fails. It is the git credentials the session is
given, which cover creating and updating branch refs, but not tag refs and not
deleting refs. The GitHub tools of the session have no way to delete a branch
either.

**Workaround:** release via the `workflow_dispatch` trigger described above,
and push the tag later from a normal clone. Merged branches are deleted by a
person, with *Delete branch* on the page of the merged pull request or on the
*Branches* page of the repository.

Note that `git ls-remote --tags origin | tail -n 5` is misleading here, because
the output is sorted lexically rather than by version: pipe it through
`sort -V` before concluding which versions are tagged.

## Language

**Everything posted to GitHub is written in English.** That covers commit
messages, pull request titles and descriptions, issue text, review comments and
replies to them, and the files in this repository, this one included. Source
code comments are part of it too: inline comments, XML doc comments and
TODO/FIXME notes.

The language a task was discussed in makes no difference. A conversation held
in German still produces an English commit message.

Older German commit messages stay as they are — history is not rewritten for
this rule, and the rule is about what is written from now on.

## Commit author

**In a public repository the author of every commit is the person the session
works for, never Claude.** GitHub builds the contributor list of a repository
from the commit authors. A commit whose author is
`Claude <noreply@anthropic.com>` is credited to the account `claude`, and the
person who did the work does not appear at all. Twelve commits were merged
into DomCR/ACadSharp that way and cannot be corrected any more.

Claude Code cloud sessions are set up with Claude as author, so this has to be
changed in every session, before the first commit:

1. Find the identity the person uses in their own commits:
   `git log -1 --format='%an <%ae>' --author=<their e-mail address>`. If the
   repository has no commit of theirs yet, ask for the name and use the
   e-mail address of their account.
2. Set it as author in every public repository of the session:
   `git config author.name "<name>"` and `git config author.email "<address>"`.
   These two settings change the author only, and they also cover merges.
   The committer stays as the session set it up. A cherry-pick or a rebase
   keeps the author of the original commit, whatever is configured: after
   picking a commit that Claude authored, run
   `git commit --amend --no-edit --reset-author`.
3. Claude is named in the `Co-Authored-By` trailer of the commit message,
   nowhere else.
4. Before every push, look at what goes out:
   `git log --format='%h %an' @{upstream}..` (or against the base branch for a
   new branch) must not list `Claude`.

This applies to this repository, to the ACadSharp fork and to every branch
that becomes a pull request to another project. Whether a repository is
public: `gh api repos/<owner>/<repo> --jq .private`.

A commit with the wrong author that is already pushed to a branch of the
session is corrected before its pull request is merged: set the author
(`git commit --amend --author=...` or a rebase) and push with
`--force-with-lease`. Say so before rewriting a branch somebody else may
already have reviewed. Once the commit is merged, the author is final.

## No links to Claude sessions

**Nothing written to a public repository links to a Claude Code session.** A
session link (`https://claude.ai/code/session_...`) points into the account of
the person the session works for; it does not belong in public history. Leave
it out of:

- commit messages: no `Claude-Session:` trailer, even when the session's
  attribution settings ask for one;
- pull request and issue descriptions, comments and reviews;
- the files of the repository.

Claude is named in the `Co-Authored-By` trailer only. A footer such as
`_Generated by [Claude Code](https://claude.ai/code)_` links to the product,
not to a session, and may stay.

This applies to this repository, to the ACadSharp fork and to every branch
that becomes a pull request to another project. Before every push,
`git log --format=%B @{upstream}..` (or against the base branch for a new
branch) must not contain `claude.ai/code/session`. A link that is already
pushed is removed like a wrong author: before the merge by rewriting the
branch with `--force-with-lease`, in a description or comment by editing it.
Once a commit is merged, its message is final.

## Relation to the ShapeIt kernel

ShapeIt (FriendsOfCADability/ShapeIt, branch `develop`) carries its own copy
of the CADability kernel. The two kernels are **not merged**, but master stays
as close to ShapeIt as it sensibly can (decided 2026-12-12):

- Fixes from ShapeIt are ported when master has the same bug.
- Larger parts are ported too when they are useful, even if they need
  ShapeIt's infrastructure (`ISurface.Domain`, `ParallelepipedHull`,
  `BooleanOperation`, ...). Port them with ShapeIt's names, structure and
  tests, so that later changes in ShapeIt can follow with little effort.
- Measure first. Where master is better (correctness or speed, e.g. the boolean
  sweep in `tests/CADability.BooleanSweep`), master's code stays, and the
  ShapeIt part is used only where master has nothing of its own.

What was compared, ported or left out, and why, is recorded in `TODO.md`,
section "ShapeIt fork: changes not yet ported".
