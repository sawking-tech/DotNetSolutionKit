namespace DotsKit.Core.Planning;

/// <summary>
/// Pre-execution plan invariants (issue #270 &amp; #274): validates every derived plan in memory
/// before a single file is written to disk.
/// </summary>
internal static class PlanValidator
{
    /// <summary>
    /// Verifies that every expected path appears exactly once across the plan tree, no structural-aggregator
    /// file enters node merge paths, and no non-shared node is left empty.
    /// </summary>
    public static void ValidatePlan(
        IReadOnlyList<PlanNode> nodes,
        IReadOnlyCollection<string> expectedPaths,
        Func<string, bool>? isStructuralAggregator = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        var aggregators = new List<string>();

        foreach (var node in nodes)
        {
            if (node.Name != UpgradeParts.Shared && node.Paths.Count == 0 && node.Children.Count == 0)
            {
                throw new InvalidOperationException($"The plan contains an empty non-shared node '{node.Name}', which is a defect of the cut.");
            }

            foreach (var path in node.Paths.Concat(node.Children.SelectMany(c => c.Paths)))
            {
                if (!seen.Add(path))
                {
                    duplicates.Add(path);
                }

                if (isStructuralAggregator is not null && isStructuralAggregator(path))
                {
                    aggregators.Add(path);
                }
            }
        }

        if (duplicates.Count > 0)
        {
            var sample = duplicates.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(8);
            throw new InvalidOperationException(
                $"The plan duplicates {duplicates.Count} path(s) across nodes, which is a defect of the cut: {string.Join(", ", sample)}.");
        }

        if (aggregators.Count > 0)
        {
            var sample = aggregators.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(8);
            throw new InvalidOperationException(
                $"The plan places {aggregators.Count} structural-aggregator file(s) in merge nodes: {string.Join(", ", sample)}.");
        }

        var expectedSet = expectedPaths as IReadOnlySet<string> ?? expectedPaths.ToHashSet(StringComparer.Ordinal);
        var unexpected = seen.Where(p => !expectedSet.Contains(p)).Order(StringComparer.Ordinal).ToList();
        if (unexpected.Count > 0)
        {
            throw new InvalidOperationException(
                $"The plan contains {unexpected.Count} unexpected path(s) not in the diff: {string.Join(", ", unexpected.Take(8))}.");
        }

        var lost = expectedPaths.Where(p => !seen.Contains(p)).Order(StringComparer.Ordinal).ToList();
        if (lost.Count > 0)
        {
            throw new InvalidOperationException(
                $"The plan holds {lost.Count} file(s) of the diff in no node, which is a defect of the cut: {string.Join(", ", lost.Take(8))}"
                + (lost.Count > 8 ? $" and {lost.Count - 8} more." : string.Empty));
        }
    }

    /// <summary>
    /// Validates the strict weak ordering axioms (reflexivity, antisymmetry, transitivity) for a custom
    /// resolver's <c>compareTo</c> function (#270 invariant 1) before accepting a plan built with it.
    /// </summary>
    public static void ValidateComparator<T>(IReadOnlyList<T> sample, Func<T, T, int> compare, string resolverName)
    {
        for (var i = 0; i < sample.Count; i++)
        {
            var self = Math.Sign(compare(sample[i], sample[i]));
            if (self != 0)
            {
                throw new InvalidOperationException(
                    $"Resolver '{resolverName}' violates reflexivity on '{sample[i]}': compareTo(x, x) returned {self} instead of 0.");
            }

            for (var j = i + 1; j < sample.Count; j++)
            {
                var ab = Math.Sign(compare(sample[i], sample[j]));
                var ba = Math.Sign(compare(sample[j], sample[i]));
                if (ab != -ba)
                {
                    throw new InvalidOperationException(
                        $"Resolver '{resolverName}' violates antisymmetry on ('{sample[i]}', '{sample[j]}'): compareTo(a, b)={ab}, compareTo(b, a)={ba}.");
                }
            }
        }

        for (var i = 0; i < sample.Count; i++)
        {
            for (var j = 0; j < sample.Count; j++)
            {
                var ab = Math.Sign(compare(sample[i], sample[j]));
                if (ab > 0)
                {
                    continue;
                }

                for (var k = 0; k < sample.Count; k++)
                {
                    var bc = Math.Sign(compare(sample[j], sample[k]));
                    if (bc > 0)
                    {
                        continue;
                    }

                    var ac = Math.Sign(compare(sample[i], sample[k]));
                    if (ac > 0 || ((ab < 0 || bc < 0) && ac >= 0))
                    {
                        throw new InvalidOperationException(
                            $"Resolver '{resolverName}' violates transitivity on ('{sample[i]}', '{sample[j]}', '{sample[k]}'): ab={ab}, bc={bc}, ac={ac}.");
                    }
                }
            }
        }
    }
}
