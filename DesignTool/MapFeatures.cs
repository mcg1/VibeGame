namespace VibeGame.DesignTool;

/// <summary>Which map edges ground enemies can walk to the hub from.</summary>
public sealed class RouteReport
{
    public static readonly string[] SideNames = ["North", "East", "South", "West"];
    public bool[] Sides { get; } = new bool[4];
    // Tiles changed to passable terrain to open blocked sides.
    public List<int> Carved { get; } = [];
    // Tiles covered by some route from the hub that is wide enough.
    public bool[] Reached { get; internal set; } = [];
    public bool AllOpen => Sides.All(x => x);
}

public sealed record ResourceResult(string Material, int Wanted, int Placed, int Tiles, bool StartingWanted, bool StartingPlaced);

internal static class RouteCheck
{
    private const int StepCost = 1, CarveCost = 25;

    public static RouteReport Apply(byte[] tiles, int[] choices, byte[] art, int w, int h, (int X, int Y) hub, int width,
        TerrainPalette palette, int[]? zones, IReadOnlyList<Zone>? zoneRules, CancellationToken token)
    {
        int n = w * h;
        var report = new RouteReport();
        bool Passable(int i) => palette.Variants[tiles[i]][choices[i]].Passable;

        IEnumerable<int> Neighbors(int i)
        {
            int x = i % w, y = i / w;
            if (x > 0) yield return i - 1;
            if (x + 1 < w) yield return i + 1;
            if (y > 0) yield return i - w;
            if (y + 1 < h) yield return i + w;
        }

        // Ground preferred, then sand: the passable terrain that may replace a tile without breaking a rule.
        (int Kind, int Index)? Replacement(int i)
        {
            double distance = Math.Sqrt(Math.Pow(i % w - hub.X, 2) + Math.Pow(i / w - hub.Y, 2));
            foreach (int kind in new[] { TerrainKind.Ground, TerrainKind.Sand })
                for (int k = 0; k < palette.Variants[kind].Count; k++)
                {
                    var rule = palette.Variants[kind][k];
                    if (!rule.Passable || distance < rule.MinHub || DesignDocument.RuleNames(rule.OnlyOn).Length > 0) continue;
                    if (zones is not null && !ZoneMap.AllowsAt(zoneRules!, zones, w, i, rule)) continue;
                    if (Neighbors(i).Any(j =>
                    {
                        var other = palette.Variants[tiles[j]][choices[j]];
                        return Contains(rule.NotNextTo, other.Name) || Contains(other.NotNextTo, rule.Name);
                    })) continue;
                    return (kind, k);
                }
            return null;
        }

        // A position is the top-left corner of a width x width square that an enemy occupies.
        int cols = w - width + 1, rows = h - width + 1;
        bool Fits(int p)
        {
            for (int dy = 0; dy < width; dy++)
                for (int dx = 0; dx < width; dx++)
                    if (!Passable(p + dy * w + dx)) return false;
            return true;
        }
        bool OnSide(int p, int side) => side switch
        {
            0 => p / w == 0,
            1 => p % w == cols - 1,
            2 => p / w == rows - 1,
            _ => p % w == 0,
        };
        IEnumerable<int> Steps(int p)
        {
            int x = p % w, y = p / w;
            if (x > 0) yield return p - 1;
            if (x + 1 < cols) yield return p + 1;
            if (y > 0) yield return p - w;
            if (y + 1 < rows) yield return p + w;
        }

        var reached = new bool[n];
        void Flood()
        {
            Array.Clear(reached);
            var queue = new Queue<int>();
            for (int y = Math.Max(0, hub.Y - 5); y <= Math.Min(rows - 1, hub.Y + 4); y++)
                for (int x = Math.Max(0, hub.X - 5); x <= Math.Min(cols - 1, hub.X + 4); x++)
                {
                    int p = y * w + x;
                    if (Fits(p)) { reached[p] = true; queue.Enqueue(p); }
                }
            while (queue.TryDequeue(out int p))
                foreach (int next in Steps(p))
                    if (!reached[next] && Fits(next)) { reached[next] = true; queue.Enqueue(next); }
            Array.Clear(report.Sides);
            for (int p = 0; p < n; p++)
                if (reached[p])
                    for (int side = 0; side < 4; side++)
                        if (OnSide(p, side)) report.Sides[side] = true;
        }

        // Cheapest way from the reached area to a blocked side, preferring to walk over terrain that is already open.
        void Carve(int side)
        {
            var cost = new int[n];
            var from = new int[n];
            Array.Fill(cost, int.MaxValue);
            var queue = new PriorityQueue<int, int>();
            for (int p = 0; p < n; p++)
                if (reached[p]) { cost[p] = 0; from[p] = -1; queue.Enqueue(p, 0); }
            var replaceable = new sbyte[n];
            bool CanOpen(int i)
            {
                if (replaceable[i] == 0) replaceable[i] = (sbyte)(Replacement(i) is null ? -1 : 1);
                return replaceable[i] > 0;
            }
            while (queue.TryDequeue(out int p, out int at))
            {
                token.ThrowIfCancellationRequested();
                if (at > cost[p]) continue;
                if (OnSide(p, side))
                {
                    for (int step = p; step >= 0 && !reached[step]; step = from[step])
                        for (int dy = 0; dy < width; dy++)
                            for (int dx = 0; dx < width; dx++)
                            {
                                int i = step + dy * w + dx;
                                if (Passable(i) || Replacement(i) is not { } open) continue;
                                tiles[i] = (byte)open.Kind;
                                choices[i] = open.Index;
                                art[i] = (byte)(TerrainArt.Hash2(i % w, i / w, 91) * 8);
                                report.Carved.Add(i);
                                foreach (int near in Neighbors(i))
                                    if (tiles[near] == TerrainKind.Deep) tiles[near] = TerrainKind.Shallow;
                            }
                    return;
                }
                foreach (int next in Steps(p))
                {
                    int price = StepCost;
                    bool blocked = false;
                    for (int dy = 0; dy < width && !blocked; dy++)
                        for (int dx = 0; dx < width; dx++)
                        {
                            int i = next + dy * w + dx;
                            if (Passable(i)) continue;
                            if (!CanOpen(i)) { blocked = true; break; }
                            price += CarveCost;
                        }
                    if (blocked || at + price >= cost[next]) continue;
                    cost[next] = at + price;
                    from[next] = p;
                    queue.Enqueue(next, at + price);
                }
            }
        }

        Flood();
        for (int side = 0; side < 4; side++)
        {
            if (report.Sides[side]) continue;
            Carve(side);
            Flood();
        }

        var covered = new bool[n];
        for (int p = 0; p < n; p++)
            if (reached[p])
                for (int dy = 0; dy < width; dy++)
                    for (int dx = 0; dx < width; dx++)
                        covered[p + dy * w + dx] = true;
        report.Reached = covered;
        return report;
    }

    private static bool Contains(string list, string name) =>
        DesignDocument.RuleNames(list).Contains(name, StringComparer.OrdinalIgnoreCase);
}

internal static class ResourcePlacer
{
    // Starting sites are placed this far from the hub.
    public const int StartNear = 7, StartFar = 28;

    /// <summary>Returns a resource index + 1 for each tile (0 for none) and what could be placed.</summary>
    public static (byte[] Map, List<ResourceResult> Results) Place(byte[] tiles, int[] choices, int w, int h,
        (int X, int Y) hub, TerrainPalette palette, IReadOnlyList<Resource> resources, uint seed, CancellationToken token)
    {
        int n = w * h;
        var map = new byte[n];
        var results = new List<ResourceResult>();
        double Distance(int i) => Math.Sqrt(Math.Pow(i % w - hub.X, 2) + Math.Pow(i / w - hub.Y, 2));

        // Sites keep a one-tile gap from each other so each stays distinct.
        var site = new HashSet<int>();
        bool Free(int i)
        {
            if (map[i] != 0) return false;
            int x = i % w, y = i / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < w && ny < h && map[ny * w + nx] != 0 && !site.Contains(ny * w + nx)) return false;
                }
            return true;
        }

        // Starting sites go first, so ordinary sites never crowd them out.
        var random = resources.Select(r => new Random(unchecked((int)(seed ^ TerrainWorld.HashSeed(r.Material))))).ToArray();
        var allowed = resources.Select(r =>
        {
            var names = DesignDocument.RuleNames(r.Terrains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ok = new bool[n];
            for (int i = 0; i < n; i++) ok[i] = names.Contains(palette.Variants[tiles[i]][choices[i]].Name) && Distance(i) > 4.6;
            return ok;
        }).ToArray();

        // Grows an irregular blob over eligible tiles. A site counts only if at least half the requested size fits.
        bool TrySite(int r, int start, int minDistance, ref int total)
        {
            site.Clear();
            var frontier = new PriorityQueue<int, double>();
            var seen = new HashSet<int> { start };
            frontier.Enqueue(start, 0);
            int sx = start % w, sy = start / w;
            while (site.Count < resources[r].SiteSize && frontier.TryDequeue(out int i, out _))
            {
                if (!allowed[r][i] || !Free(i) || Distance(i) < minDistance) continue;
                map[i] = (byte)(r + 1);
                site.Add(i);
                int x = i % w, y = i / w;
                void Add(int next)
                {
                    if (!seen.Add(next)) return;
                    double dx = next % w - sx, dy = next / w - sy;
                    frontier.Enqueue(next, Math.Sqrt(dx * dx + dy * dy) * (0.6 + random[r].NextDouble() * 0.8));
                }
                if (x > 0) Add(i - 1);
                if (x + 1 < w) Add(i + 1);
                if (y > 0) Add(i - w);
                if (y + 1 < h) Add(i + w);
            }
            if (site.Count * 2 >= resources[r].SiteSize) { total += site.Count; return true; }
            foreach (int i in site) map[i] = 0;
            return false;
        }

        var totals = new int[resources.Count];
        var starting = new bool[resources.Count];
        for (int r = 0; r < resources.Count; r++)
        {
            if (!resources[r].StartingSite) continue;
            var near = Enumerable.Range(0, n).Where(i => allowed[r][i] && Distance(i) >= StartNear && Distance(i) <= StartFar)
                .OrderBy(_ => random[r].Next()).ToList();
            foreach (int start in near)
                if (Free(start) && TrySite(r, start, 0, ref totals[r])) { starting[r] = true; break; }
        }

        for (int r = 0; r < resources.Count; r++)
        {
            token.ThrowIfCancellationRequested();
            var rule = resources[r];
            int wanted = rule.Frequency == 0 ? 0 : Math.Max(1, (int)Math.Round(rule.Frequency * n / 10000.0));
            int placed = 0;
            var candidates = Enumerable.Range(0, n).Where(i => allowed[r][i] && Distance(i) >= rule.MinHubDistance).ToArray();
            // Spread sites out; the spacing follows from how many are wanted.
            double spacing = wanted == 0 ? 0 : Math.Sqrt((double)n / wanted) * 0.5;
            var centres = new List<int>();
            for (int tries = 0; placed < wanted && candidates.Length > 0 && tries < wanted * 60; tries++)
            {
                if (tries % 256 == 0) token.ThrowIfCancellationRequested();
                int start = candidates[random[r].Next(candidates.Length)];
                if (!Free(start) || centres.Any(c =>
                    Math.Abs(c % w - start % w) < spacing && Math.Abs(c / w - start / w) < spacing)) continue;
                if (!TrySite(r, start, rule.MinHubDistance, ref totals[r])) continue;
                centres.Add(start);
                placed++;
            }
            results.Add(new(rule.Material, wanted, placed, totals[r], rule.StartingSite, starting[r]));
        }
        return (map, results);
    }
}
