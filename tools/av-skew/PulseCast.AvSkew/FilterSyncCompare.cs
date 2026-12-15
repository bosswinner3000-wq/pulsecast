namespace PulseCast.AvSkew;

/// <summary>
/// Milestone 4.2 helper: reuse 1.3 flash/beep skew evaluation to compare
/// filter-off vs filter-on receiver recordings (same targets as issue #5).
/// </summary>
public static class FilterSyncCompare
{
    public const string FiltersOffMode = "filters-off";
    public const string FiltersOnMode = "filters-on";

    /// <summary>
    /// Evaluate two already-paired sample sets with the same <see cref="SkewTargets"/>.
    /// Does not invent numbers — both legs must measure independently.
    /// </summary>
    public static FilterSyncCompareReport Compare(
        IReadOnlyList<SkewSample> filtersOff,
        IReadOnlyList<SkewSample> filtersOn,
        SkewTargets? targets = null)
    {
        targets ??= new SkewTargets();
        var off = SkewMatcher.Evaluate(filtersOff, targets, FiltersOffMode);
        var on = SkewMatcher.Evaluate(filtersOn, targets, FiltersOnMode);

        string summary;
        if (off.Result == "PASS" && on.Result == "PASS")
        {
            summary = "PASS — filters on and off both within 1.3 skew bounds.";
        }
        else if (off.Result == "NOT RUN" || on.Result == "NOT RUN")
        {
            summary = "NOT RUN — need measured pairs for both filter-off and filter-on recordings.";
        }
        else
        {
            summary =
                $"FAIL — filters-off={off.Result}, filters-on={on.Result}. " +
                (on.Reason ?? off.Reason ?? "See per-leg reports.");
        }

        return new FilterSyncCompareReport(off, on, summary);
    }
}

/// <summary>Pair of 1.3-style skew reports for filter-off vs filter-on soaks.</summary>
public sealed record FilterSyncCompareReport(
    SkewReport FiltersOff,
    SkewReport FiltersOn,
    string Summary);
