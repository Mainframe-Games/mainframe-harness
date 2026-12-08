using MainframeHarness.Core.Git;

namespace MainframeHarness.Core.Tests.Git;

public class GraphLayoutTests
{
    private static Commit C(string sha, params string[] parents) =>
        new(sha, sha, parents, "a", "a@x", DateTimeOffset.UnixEpoch, sha, []);

    private static bool Has(GraphRow r, int lane, SegmentPart part) => r.Segments.Any(s => s.Lane == lane && s.Part == part);

    [Fact]
    public void Empty_history() => Assert.Empty(GraphLayout.Compute([]));

    [Fact]
    public void Linear_history_stays_in_lane_zero()
    {
        var rows = GraphLayout.Compute([C("a", "b"), C("b", "c"), C("c")]);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => { Assert.Equal(0, r.Lane); Assert.Equal(1, r.LaneCount); Assert.Empty(r.Links); });
        Assert.Equal([SegmentPart.Lower], rows[0].Segments.Select(s => s.Part));
        Assert.True(Has(rows[1], 0, SegmentPart.Upper) && Has(rows[1], 0, SegmentPart.Lower));
        Assert.Equal([SegmentPart.Upper], rows[2].Segments.Select(s => s.Part));
        Assert.Equal(rows[0].Color, rows[2].Color);
    }

    [Fact]
    public void Fork_two_children_of_one_parent()
    {
        // d and c both on b; c sits right of d and joins b's lane.
        var rows = GraphLayout.Compute([C("d", "b"), C("c", "b"), C("b", "a"), C("a")]);
        Assert.Equal(4, rows.Count);
        Assert.Equal(0, rows[0].Lane);
        Assert.Equal(1, rows[1].Lane);
        Assert.True(Has(rows[1], 0, SegmentPart.Full));
        Assert.Equal([new GraphLink(1, 0, rows[1].Color)], rows[1].Links);
        Assert.Equal(2, rows[1].LaneCount);
        Assert.Equal(0, rows[2].Lane);
        Assert.Equal(1, rows[2].LaneCount);
        Assert.NotEqual(rows[0].Color, rows[1].Color);
    }

    [Fact]
    public void Merge_forks_a_lane_and_joins_it_back()
    {
        var rows = GraphLayout.Compute([C("m", "a", "b"), C("a", "r"), C("b", "r"), C("r")]);
        Assert.Equal(0, rows[0].Lane);
        Assert.Single(rows[0].Links);
        Assert.Equal((0, 1), (rows[0].Links[0].FromLane, rows[0].Links[0].ToLane));
        Assert.True(Has(rows[0], 0, SegmentPart.Lower) && Has(rows[0], 1, SegmentPart.Lower));
        Assert.Equal(0, rows[1].Lane);
        Assert.True(Has(rows[1], 1, SegmentPart.Full));
        Assert.Equal(1, rows[2].Lane);
        Assert.True(Has(rows[2], 0, SegmentPart.Full));
        Assert.Equal((1, 0), (rows[2].Links[0].FromLane, rows[2].Links[0].ToLane));
        Assert.False(Has(rows[2], 1, SegmentPart.Lower));
        Assert.Equal(0, rows[3].Lane);
        Assert.Equal(1, rows[3].LaneCount);
    }

    [Fact]
    public void Merging_commit_converges_children_lanes()
    {
        // x and y are both children of p; y is in lane 1 and p collects both lines.
        var rows = GraphLayout.Compute([C("x", "p"), C("y", "p"), C("p")]);
        Assert.Equal(1, rows[1].Lane);
        Assert.Equal(0, rows[2].Lane);
        // Separate parents then a common child at the bottom: lanes freed and reused.
        var par = GraphLayout.Compute([C("a", "r"), C("b", "r"), C("c", "s"), C("r"), C("s")]);
        Assert.Equal(5, par.Count);
        Assert.Equal(1, par[1].Lane);
    }

    [Fact]
    public void Two_parallel_branches_use_two_lanes_with_stable_colours()
    {
        var rows = GraphLayout.Compute([C("a1", "a2"), C("b1", "b2"), C("a2", "a3"), C("b2", "b3"), C("a3"), C("b3")]);
        Assert.Equal([0, 1, 0, 1, 0, 1], rows.Select(r => r.Lane));
        Assert.Equal(rows[0].Color, rows[2].Color);
        Assert.Equal(rows[0].Color, rows[4].Color);
        Assert.Equal(rows[1].Color, rows[3].Color);
        Assert.NotEqual(rows[0].Color, rows[1].Color);
        Assert.True(Has(rows[2], 1, SegmentPart.Full));
        Assert.Equal(2, rows[2].LaneCount);
    }

    [Fact]
    public void Octopus_merge_forks_three_lanes()
    {
        var rows = GraphLayout.Compute([C("o", "a", "b", "c"), C("a", "r"), C("b", "r"), C("c", "r"), C("r")]);
        Assert.Equal(2, rows[0].Links.Count);
        Assert.Equal([(0, 1), (0, 2)], rows[0].Links.Select(l => (l.FromLane, l.ToLane)));
        Assert.Equal(3, rows[0].LaneCount);
        Assert.Equal([0, 0, 1, 2, 0], rows.Select(r => r.Lane));
        Assert.Equal([(1, 0)], rows[2].Links.Select(l => (l.FromLane, l.ToLane)));
        Assert.Equal([(2, 0)], rows[3].Links.Select(l => (l.FromLane, l.ToLane)));
        Assert.Equal(0, rows[4].Lane);
        Assert.Equal(1, rows[4].LaneCount);
    }

    [Fact]
    public void Parents_outside_the_list_run_off_the_bottom()
    {
        var rows = GraphLayout.Compute([C("a", "missing"), C("b", "missing2")]);
        Assert.True(Has(rows[0], 0, SegmentPart.Lower));
        Assert.True(Has(rows[1], 0, SegmentPart.Full));
        Assert.Equal(1, rows[1].Lane);
        Assert.True(Has(rows[1], 1, SegmentPart.Lower));
    }

    [Fact]
    public void Row_count_matches_and_colours_in_range()
    {
        var commits = new[] { C("m", "a", "b"), C("a", "r"), C("b", "r"), C("r") };
        var rows = GraphLayout.Compute(commits);
        Assert.Equal(commits.Length, rows.Count);
        Assert.All(rows, r => Assert.InRange(r.Color, 0, 7));
    }
}
