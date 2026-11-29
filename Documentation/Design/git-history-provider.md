# GitProvider — the history of a file across renames

`CSharpCodeAnalyst.History/Git/GitProvider.cs` answers the one question every history analysis (hotspots, change coupling, knowledge) is built on:

> *How often — and together with what — did **this file** change?*

Git cannot answer it directly. A commit is a snapshot of a tree and a "file" is just a path. A rename cuts the history of a file in two: an old, dead path with years of changes and a seemingly brand-new file. Long-lived files are exactly the ones most likely to have been moved, so counting per path loses the interesting hotspots.

The provider therefore gives every file that exists at `HEAD` an **id** and returns a `ChangeSetHistory` — commits, newest first, each with the files it changed — in which every item carries the id of its file, whatever the file was called when the commit was made. Everything downstream groups by this id.

It consists of three small parts:

| Part | Job |
|---|---|
| `GitCommandLine.ReadLog` | One `git log` call that delivers the whole history. |
| `GitLogReader` | Turns the output into `LogCommit`s. Pure text parsing. |
| `FileIdentityTracker` | Assigns each change to the file of today it belongs to. Pure, no git involved. |

## 1. One git call

```
git log --topo-order -m -M --name-status -z --format=<header>
```

| Option | Why |
|---|---|
| `-M` | Rename detection. Git does not store renames; it detects them when diffing (by default: at least 50 % of the content is the same). |
| `-m` | For a merge commit, print the diff against **each** parent. By default `git log` shows no diff for merges at all. |
| `--topo-order` | No commit is printed before all of its children. The tracker relies on it. |
| `-z` | Fields are NUL terminated and paths printed verbatim. Without it git quotes and escapes unusual paths. |

`--topo-order` also prints parallel branches block by block instead of interleaving them. So "newest first" means *children before parents*, not *sorted by date*: a commit can come before a newer one from another branch (in nunit: a commit and its rebased copy, the older one first). `ChangeSetHistory.GetArtifactSummary` therefore takes the newest date, not the first one it sees. `--date-order` would sort by date but interleave the branches, and the single table of names (section 2) is worse at that: a delete on one branch clears a name before the other branch is done with it. Measured on nunit, 232 change sets got lost, `FrameworkController.cs` alone lost 22 of 166 commits.

Everything that shapes the output is passed explicitly (`-c log.diffMerges=separate`, `-c log.showRoot=true`, `--no-color`, `--no-show-signature`, `--encoding=UTF-8`, `-c diff.renameLimit=…`). Otherwise the result would depend on the git configuration of the user — with `diff.renames=false` there would silently be no rename tracking at all. `GitProviderTests.ResultDoesNotDependOnTheGitConfiguration` pins this.

`git log --follow <file>` is not an alternative: it handles a single file per call and is unreliable across merges. One call per file is what made the very first version of this provider unusably slow.

### The output format

```
\x01 hash \x02 parents \x02 committer date \x02 author \x02 subject \x03 \0
\n status \0 path \0                 add, modify, delete, type change
   status \0 old path \0 path \0     rename, copy
```

For a merge, git repeats the header once per parent the merge **differs from**; `GitLogReader` folds these into one `LogCommit` with one diff per parent. A merge that is identical to one of its parents therefore has fewer diffs than parents — a fact the tracker uses.

The output is streamed, not read into one string. If the stream is cut off (git died), the reader drops the incomplete commit and stops; the non-zero exit code of git then turns into a `ProviderException`.

## 2. The idea: walk backwards and keep one table of names

The tracker reads the log from `HEAD` back to the first commit and keeps a single table:

> **name → id.** If an older commit mentions this name, which of today's files is meant?

It starts with the files at `HEAD` (each gets a fresh id) and is rewound commit by commit. A change is first assigned — its path is looked up in the table, and if it is there the commit gets an item for that id — then the table is updated:

| The commit says | What it means for older commits |
|---|---|
| Renamed `old` → `new` | Before this commit the file was called `old`: `old` now maps to the id of `new`. |
| Deleted `p` | Before this commit `p` was a file that is gone today: `p` is removed from the table. |
| Added, modified | Nothing. The name keeps its meaning. |

So a name only changes its meaning **where the history says it was given up**. Two consequences:

* A file deleted and later created again under the same path does not inherit the old history — the delete in between clears the name.
* An *add* says nothing about older commits. The same file may have been added on another branch as well (a cherry-pick, a back-port), and those commits count too.

Changes to a path that is not in the table belong to files that no longer exist. They are skipped, so there is no clean-up pass afterwards: a commit that only touched dead files simply produces no change set.

```
A  add     Utils/Helper.cs
B  edit    Utils/Helper.cs
C  rename  Utils/Helper.cs -> Core/TextHelper.cs
D  edit    Core/TextHelper.cs                         HEAD
```

Start: `Core/TextHelper.cs → id-1`. `D` is assigned to `id-1`. `C` is assigned to `id-1`, then the table becomes `Utils/Helper.cs → id-1`. `B` and `A` use that name and are assigned to `id-1` as well: four changes for one file.

## 3. Merges

A merge commit is used for two things.

**What counts as a change of the merge itself.** Only the files that differ from *every* parent. Everything else merely arrives from one of the branches and was already counted at the commit that did the work. A merge that just combines two branches therefore contributes nothing and is not part of the result.

> This includes files both branches changed and git merged automatically: the result differs from both parents. Git cannot tell an automatic merge from a hand-resolved conflict with these options. `git log --remerge-diff` could, at the price of re-doing every merge (about 5 s for 2 250 merges); it is not used.

**Learning names early.** There is one table for the whole commit graph, but on parallel branches a file can have different names at the same time. The diffs of the merge against its parents bridge that: a rename (or delete) against *any* parent names a path that is not in use after the merge, and the same rule as above is applied.

```
main:     A ---- C (edit Report.cs) ---- M
            \                          /
feature:     B (rename to ReportWriter.cs)
```

Compared to `C`, the merge shows `Report.cs → ReportWriter.cs`. So when `C` is processed — possibly before `B`, the order of the two branches is up to git — `Report.cs` already maps to the right id.

## 4. What it does not get right

One table for the whole graph is what keeps the tracker small; it is also an approximation. Rename detection is a heuristic to begin with, so exact bookkeeping on top of it buys less than it seems. The known cases:

* **A rename git does not detect.** If less than half of the content survives, git reports a delete and an add and the history is cut there. A branch that renames *and* rewrites a file is fine as long as the rename is its own commit (`RenamedAndRewrittenOnBranch_DoesNotDependOnTheFileNames`).
* **A delete that did not win.** A file deleted on one branch but kept by the merge: when the delete commit is processed, the name is cleared, and commits of the other branch that git prints later are missed.
* **Two files with the same origin.** A file renamed differently on two branches where both survive: only one can inherit the history before the split. This produces a warning naming both files.
* **A reused path on a parallel branch.** Commits of a dead file can be assigned to a new file of the same name if git prints them before the delete.

All of them lose or misplace a few commits of one file; none aborts the import. Two sanity checks produce warnings: a file at `HEAD` without any commit, and fewer commits read than `git rev-list --count HEAD` reports.

## 5. Why not one table per branch

Until November 2026 the provider did the exact thing: it read the commit graph with LibGit2Sharp, walked it forward from the root commits and kept a `path ↔ id` table (a *scope*) per commit, cloned at every branch point and merged at every merge commit, resetting an id whenever two branches disagreed.

It was replaced because the simple version is faster, smaller and — measured on real repositories — loses less history:

| Repository | Commits / merges | Before | Now | Files losing commits compared to plain path counting (before → now) |
|---|---|---|---|---|
| CSharpCodeAnalyst | 708 / 24 | 1–3 s, 18 MB | 0.7 s, 6 MB | 1 → 1 |
| MiKo-Analyzers | 7 703 / 2 250 | 14 s, 717 MB | 1.1 s, 18 MB | 25 → 7 |
| colibri | 5 150 / 1 793 | 7 s, 271 MB | 1.4 s, 14 MB | 47 → 2 |

For about 96–97 % of the files both versions find exactly the same commits. The differences come from the rename heuristics (libgit2 and git do not agree on borderline cases) and from the cases where the old version silently dropped one branch: the same path added on two branches kept the id of the first parent only, and an ambiguous merge reset the id and with it the whole history of the file before the merge.

## 6. Walkthrough: the FileIdentityTracker in the code

Sections 2 and 3 describe the rules. This section follows them through `FileIdentityTracker.cs`, using a small repository built for this purpose. The output below is real: the git command of section 1, with short hashes and the control characters made visible (`␀` = NUL, `⟨ | ⟩` = `\x01 \x02 \x03`).

```
*   M        merge feature into main
|\
| * B2       edit Other.cs
| * B        rename Report.cs -> ReportWriter.cs
* | C        edit Report.cs and Other.cs
|/
* A          add Report.cs and Other.cs
```

```
⟨6e71b81|d39e779 aee1985|…|M⟩␀
M␀Other.cs␀R100␀Report.cs␀ReportWriter.cs␀       M against C (first parent)
⟨6e71b81|d39e779 aee1985|…|M⟩␀
M␀Other.cs␀M␀ReportWriter.cs␀                    M against B2 (second parent)
⟨aee1985|1152693|…|B2⟩␀  M␀Other.cs␀
⟨1152693|a325488|…|B⟩␀   R100␀Report.cs␀ReportWriter.cs␀
⟨d39e779|a325488|…|C⟩␀   M␀Other.cs␀M␀Report.cs␀
⟨a325488||…|A⟩␀          A␀Other.cs␀A␀Report.cs␀
```

Git prints the feature branch (`B2`, `B`) before `C` here. That is `--topo-order` keeping one branch together; it could just as well be the other way round.

### 6.1 From text to `LogCommit`

`GitLogReader.Read` turns this into one `LogCommit` per commit. `LogCommit` and `LogChange` are our own types, nothing from git:

* A header token (starts with `\x01`) starts a new commit. If it carries the **same hash** as the current one, it is the merge again, compared to its next parent: the reader stays on that commit and only starts a new diff.
* Every entry after a header goes into the current diff, `Diffs[^1]`. A rename or copy reads one token more, the old path, which becomes `FromPath`.

So `M` becomes one `LogCommit` with `Parents = [C, B2]` and two diffs, in parent order:

| `Diffs[0]` (against `C`) | `Diffs[1]` (against `B2`) |
|---|---|
| `Edit Other.cs` | `Edit Other.cs` |
| `Rename Report.cs → ReportWriter.cs` | `Edit ReportWriter.cs` |

Every other commit has exactly one diff. A merge that is identical to one of its parents has fewer diffs than parents, because git prints no header for an empty diff.

### 6.2 The state

| Field | Content |
|---|---|
| `_nameToId` | The table of section 2: name → id, valid for the commits **not seen yet**. |
| `_idToHeadPath` | id → path at `HEAD`. Only for warnings and `GetFilesWithoutHistory`. |
| `_idsWithHistory` | ids that got at least one item. |
| `_idsSeenAdded` | ids an add was seen for. Only used by `WarnIfAmbiguous`. |

The constructor gives every file at `HEAD` a new id and puts it into both tables. In the example: `Other.cs → id-1`, `ReportWriter.cs → id-2`.

### 6.3 `Apply`: one commit, two steps

```csharp
var items = CreateItems(commit);   // 1. Which of today's files did this commit change?
RewindNames(commit);               // 2. What do the names mean before this commit?
```

The order matters. A commit describes its changes with the names valid **after** it, and that is the state of the table when the commit arrives. Only afterwards is the table moved one step into the past.

If there are no items, `Apply` returns `null` and the commit is not part of the result.

### 6.4 `CreateItems`: look up each change

For each change from `GetOwnChanges` (6.5):

1. **Delete or unknown status** → skip. A deleted file is not one of today's files.
2. **Path not in `_nameToId`** → skip. The change belongs to a file that is gone today.
3. **Add or copy** → remember the id in `_idsSeenAdded`.
4. **Id already in this commit** → skip. Two names of the same file in one commit count once.
5. Otherwise create a `ChangeItem` with the id. `ServerPath` is the path **at that commit**, so it can differ from the path at `HEAD`. The id is what connects the items of one file.

### 6.5 `GetOwnChanges`: what the commit itself changed

| Commit | Result |
|---|---|
| Not a merge | Its one diff. |
| Merge with `Diffs.Count < Parents.Count` | Nothing. The merge is identical to at least one parent, so no file differs from all of them. |
| Any other merge | The entries of `Diffs[0]` whose path appears in **every** other diff too. |

The third case reads: *keep every candidate from `Diffs[0]` that each of the other diffs contains as well.* `Diffs[0]` is only the list of candidates. Any diff would do, because a path has to be in all of them anyway.

The `Count` check is needed for correctness, not only as a shortcut. With a diff missing, `Skip(1)` could be empty, `All` on an empty list is `true`, and every change of the other branch would be counted for the merge.

For `M`: the paths in `Diffs[1]` are `{Other.cs, ReportWriter.cs}`. Both candidates of `Diffs[0]` are in it, so `M` gets two items. `Other.cs` was changed on both branches and merged by git. `ReportWriter.cs` exists in `C` only under its old name, and in `B2` it lacks the edit of `C`. Both differ from both parents. That is the rule of section 3, including its limitation: an automatic merge counts as a change.

### 6.6 `RewindNames`: move the table one commit into the past

It reads **all** diffs, not only the own changes. The diffs of a merge say which names are not in use after the merge, and that is what the table needs for the commits of the other branch.

| Change | Entry in `before` |
|---|---|
| `Delete p` | `p → null` (gone). With `TryAdd`: an entry already there wins. |
| `Rename old → new`, `new` in the table | `old → id of new`. Overwrites a delete from another diff. |
| `Rename old → new`, `new` unknown | `old → null`: a file that does not exist today. |
| Add, edit | nothing |

A rename wins over a delete because it says more: which file the name belonged to, not only that the name is free.

Only then is `before` applied: `null` removes the name, an id sets it. Collecting first means all renames of a commit happen at once. A commit that swaps two names (`a → b`, `b → a`) would otherwise read a value it had just overwritten.

The new name stays in the table. After a rename both names point to the same id, which is why one table is enough for two branches that call the file differently (section 3).

### 6.7 The example, commit by commit

| Commit | Items | Table afterwards |
|---|---|---|
| start | | `Other.cs → id-1`, `ReportWriter.cs → id-2` |
| `M` | `id-1` (Other.cs), `id-2` (ReportWriter.cs) | + `Report.cs → id-2`, learned from `Diffs[0]` |
| `B2` | `id-1` | unchanged |
| `B` | `id-2` (rename) | unchanged: `Report.cs → id-2` is already there |
| `C` | `id-1`, `id-2` (as `Report.cs`) | unchanged |
| `A` | `id-1`, `id-2` (as `Report.cs`) | unchanged: an add rewinds nothing |

`C` is the interesting row. On `main` the file was still called `Report.cs`, and the only rename commit, `B`, is on the other branch. Had git printed `C` before `B`, the name would still be known, because `M` already taught it. Without the merge diffs, `C` would be lost.

### 6.8 Warnings and the end of the walk

* `WarnIfAmbiguous`: `RewindNames` is about to point a name at a different id than the one it has. If an add was seen for the current id, the name was simply reused and there is no warning. Otherwise two of today's files go back to the same origin (section 4); the later one wins and the warning names both.
* `GetFilesWithoutHistory`: files at `HEAD` that never got an item. `GitProvider.ExtractChangeSets` turns each one into a warning.

### 6.9 Where the result goes

`GitProvider.ExtractChangeSets` collects the change sets in the order git delivers them. `ChangeSetHistory.GetArtifactSummary` groups the items by id. Because the order is *children before parents* and not *by date*, it takes the newest date over all commits of a file, not the date of the first one it sees (section 1).

## 7. Tests

* `GitLogReaderTests` — the format, including unusual paths and truncated output.
* `FileIdentityTrackerTests` — the rules of sections 2, 3 and 6 on hand-built commits.
* `GitProviderTests` — the whole provider against small repositories created with the git command line at test time (`TestGitRepository`). They need `git` on the path and are skipped without it.
