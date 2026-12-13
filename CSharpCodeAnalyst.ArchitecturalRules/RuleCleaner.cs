using CSharpCodeAnalyst.ArchitecturalRules.Rules;

namespace CSharpCodeAnalyst.ArchitecturalRules;

/// <summary>
///     Removes rule lines that currently have no effect because one of their patterns matches no
///     code element. The operation is intentionally <b>behaviour-preserving</b>: it only drops rules
///     whose removal cannot change the analysis result.
///     <para>
///         <see cref="RestrictRule" /> with an unmatched target needs a two-pass check: on its own
///         it still constrains its source ("may only depend on itself"), so dropping it would weaken
///         enforcement. When another kept <see cref="RestrictRule" /> already covers every element
///         of its resolved source set, however, the dead-target line adds neither source elements
///         nor allowed targets (and cannot bridge two otherwise disjoint groups), so removing it
///         leaves the analysis result identical.
///     </para>
/// </summary>
public static class RuleCleaner
{
    public static (string CleanedText, int RemovedCount) RemoveUnusedRules(
        string rulesText,
        CodeGraph.Graph.CodeGraph graph)
    {
        if (string.IsNullOrEmpty(rulesText))
        {
            return (rulesText, 0);
        }

        // Split on '\n' and re-join on '\n' so the original line endings and any comment / blank
        // lines are preserved untouched.
        var lines = rulesText.Split('\n');
        var removeLine = new bool[lines.Length];
        var keptRestrictSources = new List<HashSet<string>>();
        var deadTargetRestricts = new List<(int LineIndex, HashSet<string> SourceIds)>();

        // Pass 1: evaluate every self-contained rule and collect all kept RESTRICT source sets
        // before deciding on RESTRICT rules with an unmatched target (a covering RESTRICT rule
        // may appear later in the file).
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//"))
            {
                continue;
            }

            RuleBase rule;
            try
            {
                rule = RuleParser.ParseRule(trimmed);
            }
            catch (Exception)
            {
                // Not a rule we understand - never touch it.
                continue;
            }

            if (rule is RestrictRule restrictRule)
            {
                var sourceIds = PatternMatcher.ResolvePattern(restrictRule.Source, graph);
                if (sourceIds.Count == 0)
                {
                    removeLine[i] = true;
                    continue;
                }

                var targetIds = PatternMatcher.ResolvePattern(restrictRule.Target, graph);
                if (targetIds.Count > 0)
                {
                    keptRestrictSources.Add(sourceIds);
                }
                else
                {
                    deadTargetRestricts.Add((i, sourceIds));
                }

                continue;
            }

            if (IsIneffective(rule, graph))
            {
                removeLine[i] = true;
            }
        }

        // Pass 2: drop a RESTRICT with an unmatched target only when its resolved source set is a
        // subset of a single kept RESTRICT rule's source set. Requiring a single covering rule
        // guarantees that removing the line neither un-restricts any element nor splits a merged
        // RestrictRuleGroup partition that this line bridged. Broader sets are processed first so
        // the outcome does not depend on line order when multiple dead-target rules overlap.
        foreach (var (lineIndex, sourceIds) in deadTargetRestricts.OrderByDescending(c => c.SourceIds.Count))
        {
            if (keptRestrictSources.Any(sourceIds.IsSubsetOf))
            {
                removeLine[lineIndex] = true;
            }
            else
            {
                keptRestrictSources.Add(sourceIds);
            }
        }

        var kept = new List<string>(lines.Length);
        var removed = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (removeLine[i])
            {
                removed++;
            }
            else
            {
                kept.Add(lines[i]);
            }
        }

        return (string.Join("\n", kept), removed);
    }

    /// <summary>
    ///     Whether a non-RESTRICT rule is ineffective (removing it cannot change the analysis result).
    /// </summary>
    private static bool IsIneffective(RuleBase rule, CodeGraph.Graph.CodeGraph graph)
    {
        // A scoped code element metric rule is dead when its pattern matches nothing.
        if (rule is CodeElementMetricRule elementMetricRule)
        {
            return elementMetricRule.Source.Length > 0 &&
                   PatternMatcher.ResolvePattern(elementMetricRule.Source, graph).Count == 0;
        }

        // A NOCYCLES rule is dead when its path matches no element.
        if (rule is NoCyclesRule noCyclesRule)
        {
            return PatternMatcher.ResolveSubtree(noCyclesRule.Source, graph).Count == 0;
        }

        if (rule is not DependencyRule dependencyRule)
        {
            // A system metric rule has no pattern, it always applies.
            return false;
        }

        var sourceEmpty = PatternMatcher.ResolvePattern(dependencyRule.Source, graph).Count == 0;

        return rule switch
        {
            IsolateRule => sourceEmpty,

            // DENY and ALLOW need both ends to match to have any effect.
            TargetedDependencyRule targeted =>
                sourceEmpty || PatternMatcher.ResolvePattern(targeted.Target, graph).Count == 0,
            _ => false
        };
    }
}
