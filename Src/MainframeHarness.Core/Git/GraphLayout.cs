namespace MainframeHarness.Core.Git;

public enum SegmentPart { Full, Upper, Lower }

/// <summary>A vertical line in <paramref name="Lane"/> over the whole row, its top half or its bottom half.</summary>
public sealed record GraphSegment(int Lane, SegmentPart Part, int Color);

/// <summary>A horizontal line at the row's middle between two lanes: a branch forking off or merging into the commit's lane.</summary>
public sealed record GraphLink(int FromLane, int ToLane, int Color);

/// <summary>One row of the lane graph. The commit's dot sits in <paramref name="Lane"/>; colours are 0..7.</summary>
public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphSegment> Segments, IReadOnlyList<GraphLink> Links, int LaneCount);

/// <summary>Assigns lanes to commits in topological order (children before parents), SourceGit style.</summary>
public static class GraphLayout
{
    public const int ColorCount = 8;

    public static IReadOnlyList<GraphRow> Compute(IReadOnlyList<Commit> commitsInTopoOrder)
    {
        var expect = new List<string?>(); // per lane: the sha the line in that lane is heading for
        var colors = new List<int>();
        var nextColor = 0;
        var rows = new List<GraphRow>(commitsInTopoOrder.Count);

        int Alloc(HashSet<int> busy)
        {
            var lane = 0;
            while (lane < expect.Count && (expect[lane] is not null || busy.Contains(lane))) lane++;
            if (lane == expect.Count) { expect.Add(null); colors.Add(0); }
            colors[lane] = nextColor++ % ColorCount;
            return lane;
        }

        foreach (var commit in commitsInTopoOrder)
        {
            var segments = new List<GraphSegment>();
            var links = new List<GraphLink>();
            var matching = Enumerable.Range(0, expect.Count).Where(l => expect[l] == commit.Sha).ToList();
            var busy = new HashSet<int>(matching);
            int lane;
            if (matching.Count > 0) lane = matching[0];
            else { lane = Alloc(busy); busy.Add(lane); }
            var color = colors[lane];

            for (var l = 0; l < expect.Count; l++)
            {
                if (expect[l] is null || matching.Contains(l)) continue;
                segments.Add(new GraphSegment(l, SegmentPart.Full, colors[l]));
            }

            foreach (var m in matching)
            {
                segments.Add(new GraphSegment(m, SegmentPart.Upper, colors[m]));
                if (m != lane) links.Add(new GraphLink(m, lane, colors[m]));
            }

            foreach (var m in matching) expect[m] = null;

            for (var p = 0; p < commit.Parents.Count; p++)
            {
                var parent = commit.Parents[p];
                var existing = expect.IndexOf(parent);
                if (existing >= 0)
                {
                    // Another line already waits for this parent: join it.
                    if (existing != lane) links.Add(new GraphLink(lane, existing, p == 0 ? color : colors[existing]));
                    continue;
                }

                int target;
                if (p == 0) target = lane;
                else { target = Alloc(busy); links.Add(new GraphLink(lane, target, colors[target])); }
                busy.Add(target);
                expect[target] = parent;
                segments.Add(new GraphSegment(target, SegmentPart.Lower, colors[target]));
            }

            var laneCount = Math.Max(lane, Math.Max(segments.Select(s => s.Lane).DefaultIfEmpty(0).Max(), links.Select(k => Math.Max(k.FromLane, k.ToLane)).DefaultIfEmpty(0).Max())) + 1;
            rows.Add(new GraphRow(lane, color, segments, links, laneCount));
            while (expect.Count > 0 && expect[^1] is null) { expect.RemoveAt(expect.Count - 1); colors.RemoveAt(colors.Count - 1); }
        }

        return rows;
    }
}
