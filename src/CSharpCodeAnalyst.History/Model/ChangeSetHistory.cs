using System.Diagnostics;

namespace CSharpCodeAnalyst.History.Model;

[Serializable]
public sealed class ChangeSetHistory
{
    public ChangeSetHistory(List<ChangeSet> changeSets)
    {
        ChangeSets = changeSets;
    }

    public List<ChangeSet> ChangeSets { get; }

    /// <summary>
    ///     Returns a flat summary of all artifacts found in the commit history.
    /// </summary>
    public List<Artifact> GetArtifactSummary(IFilter filter)
    {
        // Item id -> artifact
        var artifacts = new Dictionary<string, Artifact>();

        var set = new HashSet<string>();

        // Files we already know we skip are not checked again!
        var ignoredIds = new HashSet<string>();

        foreach (var changeset in ChangeSets)
        {
            Debug.Assert(set.Add(changeset.Id)); // Change set appears only once
            foreach (var item in changeset.Items)
            {
                // The first time we see a file (id) it is the latest version of the file.
                // Either add it to the summary or ignore list.
                // Analysis path: every item carries a tracking id (see ChangeItem.Id).
                var id = item.Id!;
                if (ignoredIds.Contains(id))
                {
                    // Files we already know to be skipped are not checked again! (Performance)
                    continue;
                }

                if (!artifacts.ContainsKey(id))
                {
                    // The changeset where we see the item the first time is the latest revision!
                    // Whether we track this file at all is decided here, once, using its current
                    // (= latest) path. Older items of the same id often carry a path from before
                    // a rename, which by now no longer exists on disk and would never pass the
                    // filter or the Exists() check - that must not throw away commits we already
                    // counted for this id.

                    if (filter != null && !filter.IsAccepted(item.LocalPath))
                    {
                        ignoredIds.Add(id);
                        continue;
                    }

                    if (!Exists(item))
                    {
                        // This may still happen because we skip large merges that may contain a final rename.
                        // So we have a code metric but still believe that the file is at its former location

                        Trace.WriteLine($"Ignored file: '{item.LocalPath}'. It should exist. Possible cause: Ignored commit with too much work items containing a final rename.");
                        ignoredIds.Add(id);
                        continue;
                    }

                    artifacts[id] = CreateArtifact(changeset, item);
                }
                else if (changeset.Date > artifacts[id].Date)
                {
                    // Newest first means children before parents, not sorted by date. Parallel branches
                    // come block by block (git log --topo-order), so an older commit can be seen first.
                    // Example: a commit and its rebased copy on two branches, different committer dates.
                    artifacts[id].Date = changeset.Date;
                }

                var artifact = artifacts[id];

                // Aggregate information from earlier commits (for example number of commits etc)
                ApplyCommits(artifact);
                ApplyCommitter(artifact, changeset.Committer);
            }
        }

        // Remove entries that exist on hard disk but are removed form TFS!
        // Flatten the structure and return only the artifacts.
        return artifacts.Where(pair => !pair.Value.IsDeleted).Select(pair => pair.Value).ToList();
    }

    private static void ApplyCommitter(Artifact artifact, string committer)
    {
        artifact.Committers.Add(committer);
    }

    private static void ApplyCommits(Artifact artifact)
    {
        artifact.Commits = artifact.Commits + 1;
    }

    private static Artifact CreateArtifact(ChangeSet cs, ChangeItem item)
    {
        Debug.Assert(item.LocalPath != null);
        var artifact = new Artifact
        {
            // Analysis path: every item carries a tracking id (see ChangeItem.Id).
            Id = item.Id!,
            LocalPath = item.LocalPath,
            ServerPath = item.ServerPath,
            Commits = 0,

            // Assume first item is the latest revision. If this is deleted the item should no longer be on hard disk.
            IsDeleted = item.IsDelete(),

            Date = cs.Date
        };

        return artifact;
    }

    private bool Exists(ChangeItem item)
    {
        return item.Exists();
    }
}