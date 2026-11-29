# GitProvider — the history of a file

`CSharpCodeAnalyst.History/Git/GitProvider.cs` answers one question: how often did a file change, and together with which other files? Hotspots, change coupling and knowledge analysis all start from this.

Git cannot tell us directly. A commit only records which files exist and what is in them. It does not record that a file in this commit is the same one as in the previous commit. A rename is not stored either. Git guesses it afterwards, by comparing the content of a vanished file with a new one.

So the history of one file is spread over several names. Say `Helper.cs` was edited twice, then renamed to `TextHelper.cs`, then edited again. Searching for `TextHelper.cs` finds only the rename and the last edit, not the first two.

**The idea:** every file that exists today gets an id. We walk through the history backwards and use each rename to find out which of today's files an older name belonged to. Every change is then assigned to that id, and the analyses count per id.

## Three parts

| Part | Job |
|---|---|
| `GitCommandLine.ReadLog` | One `git log` call for the whole history. |
| `GitLogReader` | Parses the text output into `LogCommit` objects. |
| `FileIdentityTracker` | Assigns each change to a file id. Pure logic, no git. |

## 1. The git call

```
git log --topo-order -m -M --name-status -z --format=<header>
```

| Option | Why |
|---|---|
| `-M` | Detect renames. Git does not store them. It guesses by comparing content. |
| `-m` | Show the diff of a merge against **each** parent. Normally merges show nothing. |
| `--topo-order` | Children come before their parents. |
| `-z` | NUL separated, unquoted paths. |

All other settings that influence the output are passed explicitly, so the result does not depend on the user's git configuration (`GitProviderTests.ResultDoesNotDependOnTheGitConfiguration`).

`git log --follow` is no alternative. It works for one file per call, and that is far too slow.

For a merge, git prints the header once per parent. `GitLogReader` folds these into one `LogCommit` with one diff per parent.

## 2. The idea: walk backwards with one table

The tracker walks from `HEAD` back to the first commit. It keeps one table:

> **name → id**: "If an older commit mentions this name, which of today's files is meant?"

At the start the table holds the files at `HEAD`. Then, for each commit:

1. **Assign:** for every change, look up its path in the table. Found: the commit changed that file.
2. **Rewind:** update the table so it is correct for the commits *before* this one.

| The commit says | Rewind |
|---|---|
| Rename `old → new` | Before this commit the file was called `old`. Add `old → id of new`. |
| Delete `p` | Before this commit `p` was a different file, one that is gone today. Remove `p`. |
| Add, edit | Nothing. |

The example from above:

| Commit | Assign | Table afterwards |
|---|---|---|
| start | | `Core/TextHelper.cs → id-1` |
| `D` | edit `Core/TextHelper.cs` → id-1 | same |
| `C` | rename, new name found → id-1 | `Utils/Helper.cs → id-1` is added |
| `B` | edit `Utils/Helper.cs` → id-1 | same |
| `A` | add `Utils/Helper.cs` → id-1 | same |

Four changes, one file.

A change whose path is not in the table belongs to a file that no longer exists. It is skipped. A commit without any remaining change is not part of the result.

## 3. Does the order matter? Yes.

With a straight line of commits there is only one order and everything works. With branches there is not. Git has to print two parallel branches one after the other. Which one comes first is not defined.

Look at this history. The file is called `ReportWriter.cs` at `HEAD`:

```
main:     A ---- C (edit Report.cs) ---- M
            \                          /
feature:     B (rename Report.cs -> ReportWriter.cs)
```

On `main` the file is still called `Report.cs`. The rename is only on the other branch.

**Order 1: `B` before `C`.** Works.

`B` is the rename. After `B` the table knows `Report.cs → id`. `C` is processed later, finds `Report.cs`, and is counted.

**Order 2: `C` before `B`.** Breaks, if we do nothing.

Nobody has told the table yet that `Report.cs` exists. `C` looks up `Report.cs`, finds nothing, and is **skipped. The change is lost.**

So the result would depend on a coin toss of git. That is not acceptable.

### One table, but many names per file

"One table" does **not** mean "one name per file". The table is a map `name → id`, and several names can point to the same id. A rename never removes the new name. It only adds the old one:

```
Start:               ReportWriter.cs → id-2
after learning:      ReportWriter.cs → id-2
                     Report.cs       → id-2
```

Now both branches find their changes. An edit of `Report.cs` on `main` and an edit of `ReportWriter.cs` on `feature` both end up at `id-2`. Nothing is lost, as long as a name means the **same file on every branch**. When that is not true, we lose commits. These are the cases below.

### How merges fix this

The merge commit `M` knows both branches. Git shows its diff against each parent. Compared to `C` (the `main` side), the file looks renamed:

```
M against C:  rename Report.cs -> ReportWriter.cs
```

We process `M` before `B` and `C`, because children come first. During the rewind step of `M` we read **all** its diffs and learn `Report.cs → id`. Now the table is already correct when `C` arrives, in either order.

In short: *a merge tells us in advance what the names are on the other branch.*

### Where it still goes wrong

The table is global. It is not one table per branch. This keeps the code small, but it is an approximation. Some cases can still lose or misplace commits:

**A delete on one branch that did not win.**

```
main:     A ---- D (delete X) ---- M      M keeps X
            \                    /
feature:     E (edit X) ---------
```

If git prints `D` first, the delete removes `X` from the table. Then `E` finds nothing and is lost. So is every older commit of `X`. If git prints `E` first, everything is fine.

**A path reused on a parallel branch.** A dead file and a new file have the same name on different branches. If the old commits are printed before the delete, they can be assigned to the new file.

**A rename git does not detect.** If less than half of the content stays, git reports delete + add. The history is cut there.

**Two files with one origin.** A file renamed differently on two branches, and both survive. Only one can inherit the old history. This produces a warning.

All of these lose or misplace a few commits of single files. None aborts the import. Two checks produce warnings: a file at `HEAD` without any commit, and fewer commits read than `git rev-list --count HEAD` reports.

### Why not one table per branch?

Earlier versions did this: one table per commit, copied at every branch, merged at every merge. It was slower, used much more memory, and in the end lost *more* history, because merging two tables is full of ambiguous cases. The single table with the merge trick is the simpler compromise.

## 4. Merges: what counts as a change?

A merge commit has two jobs.

**1. Its own changes.** Only files that differ from **every** parent count. Everything else just arrives from a branch and was already counted at the commit that did the work. A plain merge of two branches contributes nothing.

(A file that both branches changed and git merged automatically differs from both parents. It counts. Git cannot tell this from a hand-resolved conflict with these options.)

**2. Teaching names.** All diffs of the merge go into the rewind step, as described above.

## 5. The code

`FileIdentityTracker.Apply` is the whole algorithm:

```csharp
public ChangeSet? Apply(LogCommit commit)
{
    var items = CreateItems(commit);   // 1. assign: which of today's files did this commit change?
    RewindNames(commit);               // 2. rewind: what do the names mean before this commit?
    ...
}
```

The order of the two lines matters. A commit describes its changes with the names valid *after* it. That is the state of the table when the commit arrives. Only then is the table moved one step into the past.

### `CreateItems`

For each change of the commit:

* Delete: skip. A deleted file is not a file of today.
* Path not in the table: skip. The file is gone today.
* Otherwise: create a `ChangeItem` with the id. `ServerPath` is the path *at that commit*, not at `HEAD`.
* The same id twice in one commit counts once.

Which changes are "the commit's own" (`GetOwnChanges`):

| Commit | Own changes |
|---|---|
| Normal commit | Its diff. |
| Merge, identical to one parent | None. |
| Other merge | Paths that appear in the diffs against **all** parents. |

### `RewindNames`

It reads **all** diffs of the commit, including every diff of a merge. For each change it collects what the name meant *before*:

| Change | Entry |
|---|---|
| Delete `p` | `p → gone` |
| Rename `old → new`, `new` is in the table | `old → id of new` |
| Rename, `new` is not in the table | `old → gone` |
| Add, edit | nothing |

A rename beats a delete of the same name from another diff, because it says more: which file the name belonged to.

The entries are collected first and applied afterwards. A commit that swaps two names (`a → b`, `b → a`) would otherwise read a value it has just overwritten.

After a rename both names point to the same id. That is why one table is enough for two branches that name the file differently.

### Walkthrough with a merge

The history from section 3, plus an edit of `Other.cs` on the feature branch:

```
*   M        merge feature into main
|\
| * B2       edit Other.cs
| * B        rename Report.cs -> ReportWriter.cs
* | C        edit Report.cs and Other.cs
|/
* A          add Report.cs and Other.cs
```

`M` has two diffs, one per parent:

| Against `C` | Against `B2` |
|---|---|
| edit `Other.cs` | edit `Other.cs` |
| rename `Report.cs → ReportWriter.cs` | edit `ReportWriter.cs` |

Start: `Other.cs → id-1`, `ReportWriter.cs → id-2`.

| Commit | Assigned to | Table afterwards |
|---|---|---|
| `M` | `id-1`, `id-2` (both files differ from both parents) | adds `Report.cs → id-2`, learned from the diff against `C` |
| `B2` | `id-1` | same |
| `B` | `id-2` | same, `Report.cs` is already known |
| `C` | `id-1`, `id-2` (as `Report.cs`) | same |
| `A` | `id-1`, `id-2` | same |

`C` is the important row. Without the merge diffs, `C` would be lost when git prints it before `B`.

### Warnings

* `WarnIfAmbiguous`: two of today's files claim the same old name. The later one wins, and the warning names both.
* `GetFilesWithoutHistory`: files at `HEAD` without any commit.

## 6. Result order

`GitProvider.ExtractChangeSets` returns the change sets in the order git printed them: children before parents, **not sorted by date**. `ChangeSetHistory.GetArtifactSummary` therefore takes the newest date of a file, not the first one it sees.

`--date-order` would sort by date, but it mixes the branches. Then a delete on one branch can clear a name while the other branch is still being processed. That loses far more commits.
