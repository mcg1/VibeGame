namespace VibeGame.DesignTool;

internal static class ZoneSearch
{
    private const int CandidatesPerAttempt = 96;

    public static (int[] Map, int Attempt) Generate(int w, int h, (int X, int Y) hub,
        IReadOnlyList<Zone> zones, TerrainPalette palette, uint seed, double featureSize, CancellationToken token,
        Func<int[], int, bool> accept, int smoothness = 50)
    {
        int n = w * h, count = zones.Count;
        var minimum = zones.Select(z => Math.Max(z.MinCount, (int)Math.Ceiling(n * z.MinPercent / 100.0))).ToArray();
        if (minimum.Sum(x => (long)x) > n)
            throw new InvalidOperationException("Zone minimum areas exceed the available tiles after rounding.");
        if (count == 1 && zones[0].MinCount > 1)
            throw new InvalidOperationException($"Zone '{zones[0].Name}' cannot have separate regions when it covers the whole map.");

        var bases = new (int Kind, TerrainPalette.Variant Terrain)[count][];
        var eligible = new bool[count][];
        for (int z = 0; z < count; z++)
        {
            token.ThrowIfCancellationRequested();
            bases[z] = Enumerable.Range(1, 4)
                .SelectMany(kind => palette.Variants[kind].Select(t => (Kind: kind, Terrain: t)))
                .Where(x => !x.Terrain.IsFallback && ZoneMap.Allows(zones[z], x.Terrain.Name) &&
                    DesignDocument.RuleNames(x.Terrain.OnlyOn).Length == 0).ToArray();
            eligible[z] = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double dx = i % w - hub.X, dy = i / w - hub.Y;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                eligible[z][i] = distance >= zones[z].MinHubDistance &&
                    bases[z].Any(x => distance >= x.Terrain.MinHub &&
                        (distance > 4.6 || (x.Kind == TerrainKind.Ground && x.Terrain.Buildable)));
            }
            if (eligible[z].Count(x => x) < minimum[z])
                throw new InvalidOperationException($"Zone '{zones[z].Name}' has insufficient eligible space or base terrain.");
        }
        if (!eligible.Any(e => e[hub.Y * w + hub.X]))
            throw new InvalidOperationException("No zone permits buildable ground at the hub.");
        for (int i = 0; i < n; i++)
            if (!eligible.Any(e => e[i]))
                throw new InvalidOperationException($"No zone permits terrain at {i % w}, {i / w}.");
        var rules = palette.Variants.Skip(1).SelectMany(v => v).Where(v => !v.IsFallback).ToArray();
        if (rules.Any(v => v.OnlyOn.Length > 0 || v.NotNextTo.Length > 0))
            foreach (var terrain in rules.Where(t => zones.Any(z => ZoneMap.Allows(z, t.Name))))
            {
                var parents = DesignDocument.RuleNames(terrain.OnlyOn);
                bool possible = Enumerable.Range(0, count).Any(z =>
                    ZoneMap.Allows(zones[z], terrain.Name) &&
                    (parents.Length == 0 || parents.Any(p => ZoneMap.Allows(zones[z], p))) &&
                    Enumerable.Range(0, n).Any(i =>
                    {
                        double dx = i % w - hub.X, dy = i / w - hub.Y;
                        double distance = Math.Sqrt(dx * dx + dy * dy);
                        return eligible[z][i] && distance >= terrain.MinHub && (parents.Length == 0 || distance > 4.6);
                    }));
                if (!possible) throw new InvalidOperationException($"Terrain '{terrain.Name}' cannot be placed in any zone under its rules.");
            }
        if (count > 1)
            for (int z = 0; z < count; z++)
                if (!bases[z].Any(x => x.Terrain.IsFlat ||
                    Enumerable.Range(0, count).Any(other => other != z && ZoneMap.Allows(zones[other], x.Terrain.Name))))
                    throw new InvalidOperationException($"Zone '{zones[z].Name}' has incompatible zone-boundary terrain rules.");

        bool Valid(int[] map, int last, bool final)
        {
            var sizes = new int[count];
            for (int i = 0; i < n; i++)
            {
                if (final && !eligible[map[i]][i]) return false;
                sizes[map[i]]++;
            }
            if (sizes[0] < minimum[0]) return false;
            var blobs = ZoneMap.RegionCounts(map, w, h, count);
            for (int z = final ? 0 : 1; z <= last; z++)
                if (sizes[z] < minimum[z] || blobs[z] < zones[z].MinCount) return false;
            if (!final) return true;
            for (int i = 0; i < n; i++)
            {
                int z = map[i];
                double dx = i % w - hub.X, dy = i / w - hub.Y;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                if (!bases[z].Any(x => distance >= x.Terrain.MinHub &&
                    (distance > 4.6 || (x.Kind == TerrainKind.Ground && x.Terrain.Buildable)) &&
                    ZoneMap.AllowsAt(zones, map, w, i, x.Terrain))) return false;
            }
            return true;
        }

        // Exponential, so slider steps change zone size by ratios. The lower half is gentler because noise finer
        // than a few tiles merges into one mass instead of making smaller zones.
        double scale = Math.Max(3, featureSize * 0.55 * Math.Pow(2, (smoothness - 50) / (smoothness < 50 ? 32.0 : 20.0)));
        // Fragments much smaller than the requested zone size are dropped.
        int fragment = (int)Math.Clamp(scale * scale / 4, 4, n / 40.0);

        for (int attempt = 0; ; attempt = checked(attempt + 1))
        {
            token.ThrowIfCancellationRequested();
            var random = new Random(unchecked((int)(seed + (uint)attempt)));
            int budget = CandidatesPerAttempt;
            int[]? answer = null;

            bool Search(int stage, int[] map)
            {
                token.ThrowIfCancellationRequested();
                if (stage == count)
                {
                    if (!Valid(map, count - 1, true) || !accept(map, attempt)) return false;
                    answer = map;
                    return true;
                }
                foreach (var layout in ReclaimedLayouts(map, w, h, stage, m => Valid(m, stage - 1, false), token, budget))
                {
                    if (budget-- <= 0) return false;
                    var available = Enumerable.Range(0, n).Where(i => layout[i] == 0 && eligible[stage][i]).ToArray();
                    if (available.Length < minimum[stage]) continue;
                    for (int sample = 0; sample < 3 && budget > 0; sample++)
                    {
                        token.ThrowIfCancellationRequested();
                        var noise = new TerrainWorld.Noise(unchecked((uint)random.NextInt64(0, 1L << 32)));
                        var ranked = available.Select(i => (Index: i, Value: noise.Fbm(i % w / scale, i / w / scale, 3)))
                            .OrderByDescending(x => x.Value).ThenBy(x => x.Index).ToArray();
                        int target = Math.Max(minimum[stage], Math.Min(n / 10, available.Length));
                        for (int growth = 0; growth < 5 && budget > 0; growth++)
                        {
                            budget--;
                            double fraction = new[] { 0.0, 0.05, 0.15, 0.3, 1.0 }[growth];
                            int take = target + (int)Math.Ceiling((available.Length - target) * fraction);
                            var mask = new bool[n];
                            for (int j = 0; j < take; j++) mask[ranked[j].Index] = true;
                            mask = Smooth(mask, layout, eligible[stage], w, h,
                                Math.Min(fragment, Math.Max(4, take / (4 * zones[stage].MinCount))));
                            var candidate = (int[])layout.Clone();
                            for (int i = 0; i < n; i++) if (mask[i]) candidate[i] = stage;
                            if (Valid(candidate, stage, false) && Search(stage + 1, candidate)) return true;
                        }
                    }
                    if (budget <= 0) return false;
                }
                return false;
            }

            if (Search(1, new int[n])) return (answer!, attempt);
        }
    }

    internal static IEnumerable<int[]> ReclaimedLayouts(int[] map, int w, int h, int stage,
        Func<int[], bool> valid, CancellationToken token, int maxWork = int.MaxValue)
    {
        yield return map;
        var blobs = Components(map, w, h)
            .Where(b => map[b[0]] > 0 && map[b[0]] < stage)
            .OrderBy(b => b.Count).ThenBy(b => b[0]).ToArray();
        var queue = new PriorityQueue<(int[] Map, int Next), (int Removed, int Order)>();
        int order = 0, work = 0;
        void Enqueue(int[] current, int start, int removed)
        {
            for (int j = start; j < blobs.Length; j++)
            {
                token.ThrowIfCancellationRequested();
                if (work++ >= maxWork) return;
                var next = (int[])current.Clone();
                foreach (int i in blobs[j]) next[i] = 0;
                if (!valid(next)) continue;
                queue.Enqueue((next, j + 1), (removed + blobs[j].Count, order++));
            }
        }
        Enqueue(map, 0, 0);
        while (queue.TryDequeue(out var item, out var priority))
        {
            token.ThrowIfCancellationRequested();
            yield return item.Map;
            Enqueue(item.Map, item.Next, priority.Removed);
        }
    }

    private static bool[] Smooth(bool[] mask, int[] layout, bool[] eligible, int w, int h, int minBlob)
    {
        bool[] Pass(bool[] source, bool dilate)
        {
            var result = new bool[source.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (layout[i] != 0 || !eligible[i]) continue;
                    bool value = !dilate;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            bool inside = nx >= 0 && ny >= 0 && nx < w && ny < h;
                            int next = inside ? ny * w + nx : 0;
                            bool permitted = inside && layout[next] == 0 && eligible[next];
                            bool neighbor = permitted ? source[next] : !dilate;
                            if (dilate) value |= neighbor; else value &= neighbor;
                        }
                    result[i] = value;
                }
            return result;
        }
        var smoothed = Pass(Pass(mask, true), false);
        var labels = smoothed.Select(x => x ? 1 : 0).ToArray();
        foreach (var blob in Components(labels, w, h))
            if (labels[blob[0]] == 1 && blob.Count < minBlob)
                foreach (int i in blob) smoothed[i] = false;
        return smoothed;
    }

    internal static List<List<int>> Components(int[] map, int w, int h)
    {
        var result = new List<List<int>>();
        var seen = new bool[map.Length];
        var pending = new Stack<int>();
        for (int i = 0; i < map.Length; i++)
        {
            if (seen[i]) continue;
            var blob = new List<int>();
            result.Add(blob);
            seen[i] = true;
            pending.Push(i);
            while (pending.Count > 0)
            {
                int cell = pending.Pop(), x = cell % w, y = cell / w;
                blob.Add(cell);
                void Add(int next)
                {
                    if (!seen[next] && map[next] == map[cell]) { seen[next] = true; pending.Push(next); }
                }
                if (x > 0) Add(cell - 1);
                if (x + 1 < w) Add(cell + 1);
                if (y > 0) Add(cell - w);
                if (y + 1 < h) Add(cell + w);
            }
        }
        return result;
    }
}

internal sealed class TerrainPlacementException(string message) : InvalidOperationException(message);
