using static VibeGame.DesignTool.TerrainArt;

namespace VibeGame.DesignTool;

public sealed record TerrainOptions(string Seed, int Width, int Height, double Water, double Mountains, double Desert, double FeatureSize,
    int[]? MinHubDistance = null, TerrainPalette? Palette = null, IReadOnlyList<Zone>? Zones = null, int ZoneSmoothness = 50,
    IReadOnlyList<Resource>? Resources = null, int RouteWidth = 0);

/// <summary>A grid of terrain tiles with per-tile variants. Rock stores its height level in the variant's high bits.</summary>
public sealed class TerrainWorld
{
    public const int HubSize = 6;

    public int W { get; }
    public int H { get; }
    public byte[] T { get; }
    public byte[] V { get; }
    public int[] Variant { get; }
    public (int X, int Y)? Hub { get; }
    public int[]? Zones { get; }
    public int ZoneAttempt { get; }
    // Resource index + 1 on each tile, 0 for none.
    public byte[] Resource { get; private init; }
    public IReadOnlyList<ResourceResult> Resources { get; private init; } = [];
    public RouteReport? Routes { get; private init; }

    public TerrainWorld(int w, int h, byte[] t, byte[] v, (int X, int Y)? hub = null, int[]? variant = null, int[]? zones = null, int zoneAttempt = 0)
    { W = w; H = h; T = t; V = v; Hub = hub; Variant = variant ?? new int[t.Length]; Zones = zones; ZoneAttempt = zoneAttempt; Resource = new byte[t.Length]; }

    public int[] Counts()
    {
        var counts = new int[5];
        foreach (var t in T) counts[t]++;
        return counts;
    }

    // Distance in tiles from the hub to the closest tile of the given kind, or null if there is none.
    public double? NearestToHub(int kind)
    {
        if (Hub is not { } hub) return null;
        double best = double.PositiveInfinity;
        for (int i = 0; i < T.Length; i++)
        {
            if (T[i] != kind) continue;
            double dx = i % W - hub.X, dy = i / W - hub.Y;
            best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
        }
        return double.IsInfinity(best) ? null : best;
    }

    // One row of tiles of a single terrain type, to show its variants without blending.
    public static TerrainWorld Row(int terrain, int rockLevel, int count)
    {
        var t = new byte[count];
        var v = new byte[count];
        for (int i = 0; i < count; i++) { t[i] = (byte)terrain; v[i] = (byte)((rockLevel << 3) | i); }
        return new TerrainWorld(count, 1, t, v);
    }

    // Nested rings from deep water to a rocky core, showing every transition and corner.
    public static TerrainWorld Rings(int w, int h)
    {
        var t = new byte[w * h];
        var v = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int ring = Math.Min(Math.Min(x, y), Math.Min(w - 1 - x, h - 1 - y));
                int i = y * w + x, r = Hi(Hash2(x, y, 5), 8);
                t[i] = (byte)Math.Min(ring, TerrainKind.Rock);
                v[i] = ring >= TerrainKind.Rock ? (byte)((Math.Min(ring - TerrainKind.Rock, 2) << 3) | r) : (byte)r;
            }
        return new TerrainWorld(w, h, t, v);
    }

    private static int Hi(double h, int n) => (int)(h * n);

    public static uint HashSeed(string s)
    {
        uint h = 2166136261;
        foreach (var c in s) h = unchecked((h ^ c) * 16777619);
        return h;
    }

    public static TerrainWorld Generate(TerrainOptions o, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (o.ZoneSmoothness is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(o.ZoneSmoothness), "Zone smoothness must be between 0 and 100.");
        int w = o.Width, h = o.Height, n = w * h;
        uint seed = HashSeed(o.Seed);
        double s = Math.Max(4, o.FeatureSize);
        var mix = new TerrainMix(o, seed, cancellationToken);
        // The background zone's terrain decides where the hub goes.
        var baseTiles = mix.Tiles(null);

        // The hub goes where there is the most buildable ground, then terrain that is not allowed near it is replaced.
        var hub = FindHub(baseTiles, w, h);
        TerrainWorld Build(int[]? zones, int zoneAttempt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var t = zones is null || mix.Uniform ? (byte[])baseTiles.Clone() : mix.Tiles(zones);
            byte Dry(int i) => mix.Dry(zones, i);
            if (o.MinHubDistance is { Length: 5 } limits && limits.Any(l => l > 0))
                ApplyHubDistances(t, w, h, hub, limits, Dry, new Noise(seed ^ 0x27d4eb2f), s);
            // A clean, buildable pad under the hub building.
            for (int y = hub.Y - 5; y <= hub.Y + 5; y++)
                for (int x = hub.X - 5; x <= hub.X + 5; x++)
                    if (x >= 0 && y >= 0 && x < w && y < h && Math.Sqrt((x - hub.X) * (x - hub.X) + (y - hub.Y) * (y - hub.Y)) <= 4.6)
                        t[y * w + x] = TerrainKind.Ground;

            // Deep water never touches land directly.
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (t[y * w + x] != TerrainKind.Deep) continue;
                    foreach (var (dx, dy) in Dirs)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx >= 0 && ny >= 0 && nx < w && ny < h && t[ny * w + nx] >= TerrainKind.Sand) { t[y * w + x] = TerrainKind.Shallow; break; }
                    }
                }

            var variants = new byte[n];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, r = Hi(Hash2(x, y, (int)seed), 8);
                    if (t[i] == TerrainKind.Rock)
                    {
                        variants[i] = (byte)((mix.RockLevel(zones, i) << 3) | r);
                    }
                    else variants[i] = (byte)r;
                }
            var choices = new int[n];
            if (o.Palette is { } palette)
            {
                double regionSize = Math.Max(8, s);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x, kind = t[i];
                        double distance = Math.Sqrt((x - hub.X) * (x - hub.X) + (y - hub.Y) * (y - hub.Y));
                        bool hubPad = distance <= 4.6;
                        bool Allowed(TerrainPalette.Variant v) => distance >= v.MinHub &&
                            DesignDocument.RuleNames(v.OnlyOn).Length == 0 &&
                            (zones is null || ZoneMap.AllowsAt(o.Zones!, zones, w, i, v)) &&
                            (zones is null || !hubPad || (kind == TerrainKind.Ground && v.Buildable));
                        var options = palette.Variants[kind];
                        if (zones is null && options.Count == 1 && DesignDocument.RuleNames(options[0].OnlyOn).Length == 0) continue;
                        var eligible = Enumerable.Range(0, options.Count).Where(j => Allowed(options[j])).ToArray();
                        if (eligible.Length == 0 && zones is not null && !hubPad)
                        {
                            foreach (int candidate in new[] { TerrainKind.Ground, TerrainKind.Sand, TerrainKind.Shallow, TerrainKind.Rock })
                            {
                                kind = candidate;
                                options = palette.Variants[kind];
                                eligible = Enumerable.Range(0, options.Count).Where(j => Allowed(options[j])).ToArray();
                                if (eligible.Length == 0) continue;
                                t[i] = (byte)kind;
                                variants[i] = (byte)(variants[i] & 7);
                                break;
                            }
                        }
                        if (eligible.Length == 0)
                            throw new TerrainPlacementException($"No eligible base terrain at {x}, {y}; check hub distances and zone-boundary terrain rules.");
                        // Keep the hub pad on the primary ground terrain.
                        if (kind == TerrainKind.Ground && hubPad && zones is null) continue;
                        double px = x / regionSize, py = y / regionSize, best = double.PositiveInfinity;
                        int bx = 0, by = 0, cx = (int)Math.Floor(px), cy = (int)Math.Floor(py);
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int gx = cx + dx, gy = cy + dy;
                                double ax = gx + Hash2(gx, gy, (int)seed), ay = gy + Hash2(gx, gy, unchecked((int)seed + 1));
                                double d2 = (px - ax) * (px - ax) + (py - ay) * (py - ay);
                                if (d2 < best) { best = d2; bx = gx; by = gy; }
                            }
                        choices[i] = Weighted(options, eligible, Hash2(bx, by, unchecked((int)seed + 2)));
                    }
            }
            if (o.Palette is { } rulesPalette && rulesPalette.Variants.Skip(1).SelectMany(v => v)
                .Any(v => v.OnlyOn.Length > 0 || v.NotNextTo.Length > 0))
                ApplyPlacementRules(t, choices, variants, w, h, hub, rulesPalette, seed, s, zones, o.Zones);
            if (zones is not null)
                for (int i = 0; i < n; i++)
                {
                    if (t[i] != TerrainKind.Deep) continue;
                    int x = i % w, y = i / w;
                    if ((x > 0 && t[i - 1] >= TerrainKind.Sand) ||
                        (x + 1 < w && t[i + 1] >= TerrainKind.Sand) ||
                        (y > 0 && t[i - w] >= TerrainKind.Sand) ||
                        (y + 1 < h && t[i + w] >= TerrainKind.Sand))
                        t[i] = TerrainKind.Shallow;
                }
            var routes = o.RouteWidth > 0 && o.Palette is { } routePalette
                ? RouteCheck.Apply(t, choices, variants, w, h, hub, o.RouteWidth, routePalette, zones, o.Zones, cancellationToken)
                : null;
            var (deposits, depositResults) = o.Resources is { Count: > 0 } && o.Palette is { } orePalette
                ? ResourcePlacer.Place(t, choices, w, h, hub, orePalette, o.Resources, seed, cancellationToken)
                : (new byte[n], []);
            return new TerrainWorld(w, h, t, variants, hub, choices, zones, zoneAttempt)
            { Routes = routes, Resource = deposits, Resources = depositResults };
        }

        if (o.Zones is not { Count: > 0 } zoneRules) return Build(null, 0);
        if (o.Palette is null) throw new InvalidOperationException("Zones require a terrain palette.");
        TerrainWorld? result = null;
        ZoneSearch.Generate(w, h, hub, zoneRules, o.Palette, seed, s, cancellationToken, (candidate, attempt) =>
        {
            try { result = Build(candidate, attempt); return true; }
            catch (TerrainPlacementException) when (zoneRules.Count > 1) { return false; }
        }, o.ZoneSmoothness);
        return result!;
    }

    private static void ApplyPlacementRules(byte[] tiles, int[] choices, byte[] art, int w, int h,
        (int X, int Y) hub, TerrainPalette palette, uint seed, double featureSize,
        int[]? zones, IReadOnlyList<Zone>? zoneRules)
    {
        var all = Enumerable.Range(1, 4)
            .SelectMany(kind => palette.Variants[kind].Select((v, index) => (Kind: kind, Index: index, Rule: v)))
            .ToArray();
        TerrainPalette.Variant At(int i) => palette.Variants[tiles[i]][choices[i]];
        bool Contains(string list, string name) => DesignDocument.RuleNames(list)
            .Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        bool Conflicts(TerrainPalette.Variant a, TerrainPalette.Variant b) =>
            Contains(a.NotNextTo, b.Name) || Contains(b.NotNextTo, a.Name);
        IEnumerable<int> Neighbors(int i)
        {
            int x = i % w, y = i / w;
            if (x > 0) yield return i - 1;
            if (x + 1 < w) yield return i + 1;
            if (y > 0) yield return i - w;
            if (y + 1 < h) yield return i + w;
        }
        double Distance(int i) => Math.Sqrt(Math.Pow(i % w - hub.X, 2) + Math.Pow(i / w - hub.Y, 2));
        bool CanPlace(int i, TerrainPalette.Variant rule) =>
            Distance(i) >= rule.MinHub && (zones is null || ZoneMap.AllowsAt(zoneRules!, zones, w, i, rule)) &&
            Neighbors(i).All(j => !Conflicts(rule, At(j)));

        // Repair conflicting base-region borders before placing dependent overlays.
        for (int i = 0; i < tiles.Length; i++)
        {
            if (Neighbors(i).All(j => !Conflicts(At(i), At(j)))) continue;
            bool fixedTile = false;
            foreach (int candidate in Neighbors(i).Prepend(i))
            {
                if (Distance(candidate) <= 4.6) continue;
                var options = palette.Variants[tiles[candidate]];
                for (int k = 0; k < options.Count; k++)
                {
                    if (DesignDocument.RuleNames(options[k].OnlyOn).Length > 0 || !CanPlace(candidate, options[k])) continue;
                    choices[candidate] = k;
                    fixedTile = true;
                    break;
                }
                if (fixedTile && Neighbors(i).All(j => !Conflicts(At(i), At(j)))) break;
            }
            if (Neighbors(i).Any(j => Conflicts(At(i), At(j))))
                throw new TerrainPlacementException($"Cannot satisfy adjacency rules near {i % w}, {i / w}.");
        }

        bool UsedInZones(TerrainPalette.Variant rule) => zones is null ||
            (!rule.IsFallback && zoneRules!.Any(z => ZoneMap.Allows(z, rule.Name)));
        var pending = all.Where(v => UsedInZones(v.Rule) && DesignDocument.RuleNames(v.Rule.OnlyOn).Length > 0).ToList();
        var done = new HashSet<string>(all.Where(v => DesignDocument.RuleNames(v.Rule.OnlyOn).Length == 0)
            .Select(v => v.Rule.Name), StringComparer.OrdinalIgnoreCase);
        while (pending.Count > 0)
        {
            int next = pending.FindIndex(v => DesignDocument.RuleNames(v.Rule.OnlyOn).All(done.Contains));
            if (next < 0) throw new TerrainPlacementException("Terrain placement rules contain a cycle or unknown terrain.");
            var overlay = pending[next];
            var parents = DesignDocument.RuleNames(overlay.Rule.OnlyOn);
            int placed = 0;
            for (int i = 0; i < tiles.Length; i++)
            {
                if (!parents.Any(p => string.Equals(p, At(i).Name, StringComparison.OrdinalIgnoreCase)) ||
                    Distance(i) <= 4.6 || !CanPlace(i, overlay.Rule)) continue;
                int gx = (int)(i % w / Math.Max(4, featureSize / 2));
                int gy = (int)(i / w / Math.Max(4, featureSize / 2));
                if (Hash2(gx, gy, unchecked((int)seed + (int)HashSeed(overlay.Rule.Name))) < 0.5) continue;
                tiles[i] = (byte)overlay.Kind;
                choices[i] = overlay.Index;
                art[i] = (byte)(Hash2(i % w, i / w, (int)seed) * 8);
                placed++;
            }
            if (placed == 0) throw new TerrainPlacementException($"Could not place '{overlay.Rule.Name}' on its allowed terrain.");
            done.Add(overlay.Rule.Name);
            pending.RemoveAt(next);
        }
        for (int i = 0; i < tiles.Length; i++)
        {
            var terrain = At(i);
            if (Distance(i) < terrain.MinHub)
                throw new TerrainPlacementException($"Terrain '{terrain.Name}' violates its minimum hub distance at {i % w}, {i / w}.");
            if (Neighbors(i).Any(j => Conflicts(terrain, At(j))))
                throw new TerrainPlacementException($"Cannot satisfy adjacency rules near {i % w}, {i / w}.");
        }
        foreach (var terrain in all)
            if (UsedInZones(terrain.Rule) && !Enumerable.Range(0, tiles.Length).Any(i => string.Equals(At(i).Name, terrain.Rule.Name, StringComparison.OrdinalIgnoreCase)))
                throw new TerrainPlacementException($"Could not place terrain '{terrain.Rule.Name}' with the current rules.");
    }

    private static int Weighted(IReadOnlyList<TerrainPalette.Variant> options, int[] eligible, double roll)
    {
        double total = eligible.Sum(j => (double)(options[j].Amount ?? 1));
        if (total <= 0) return eligible[(int)(roll * eligible.Length)];
        double at = roll * total;
        foreach (int j in eligible)
            if ((at -= options[j].Amount ?? 1) < 0) return j;
        return eligible[^1];
    }

    private static (int X, int Y) FindHub(byte[] t, int w, int h)
    {
        // Summed-area table of ground tiles, so every candidate window is scored in constant time.
        int stride = w + 1;
        var sums = new int[stride * (h + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                sums[(y + 1) * stride + x + 1] = sums[y * stride + x + 1] + sums[(y + 1) * stride + x] - sums[y * stride + x] + (t[y * w + x] == TerrainKind.Ground ? 1 : 0);
        const int r = 8;
        int margin = Math.Min(24, Math.Min(w, h) >> 2);
        (int X, int Y) hub = (w / 2, h / 2);
        double best = double.NegativeInfinity;
        for (int y = margin; y < h - margin; y += 2)
            for (int x = margin; x < w - margin; x += 2)
            {
                int x0 = Math.Max(0, x - r), y0 = Math.Max(0, y - r), x1 = Math.Min(w, x + r + 1), y1 = Math.Min(h, y + r + 1);
                int count = sums[y1 * stride + x1] - sums[y0 * stride + x1] - sums[y1 * stride + x0] + sums[y0 * stride + x0];
                double score = count / 289.0 - 0.35 * Math.Sqrt((x - w / 2.0) * (x - w / 2.0) + (y - h / 2.0) * (y - h / 2.0)) / (w * 0.7);
                if (score > best) { best = score; hub = (x, y); }
            }
        return hub;
    }

    // A terrain with limit L never appears closer than L tiles to the hub. The edge of the zone wobbles outward
    // (by up to 30%) so the cleared area looks natural instead of a perfect circle.
    private static void ApplyHubDistances(byte[] t, int w, int h, (int X, int Y) hub, int[] limits, Func<int, byte> dry, Noise wobble, double featureSize)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (limits[t[i]] <= 0) continue;
                double dist = Math.Sqrt((x - hub.X) * (x - hub.X) + (y - hub.Y) * (y - hub.Y));
                double reach = 1 + 0.3 * Math.Clamp(0.5 + 1.2 * wobble.Fbm(x / (0.6 * featureSize), y / (0.6 * featureSize), 2), 0, 1);
                if (dist >= limits[t[i]] * reach) continue;
                // Prefer the natural dry terrain for this spot, then ground, then sand. Candidates must be allowed here too.
                foreach (int candidate in new[] { dry(i), (int)TerrainKind.Ground, TerrainKind.Sand })
                    if (limits[candidate] <= 0 || dist >= limits[candidate] * 1.3) { t[i] = (byte)candidate; break; }
            }
    }

    internal static void RemoveSmall(byte[] t, int w, int h, Func<byte, bool> test, int minArea, Func<int, byte> repl)
    {
        var seen = new bool[t.Length];
        var stack = new Stack<int>();
        for (int start = 0; start < t.Length; start++)
        {
            if (seen[start] || !test(t[start])) continue;
            var cells = new List<int> { start };
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int c = stack.Pop(), cx = c % w, cy = c / w;
                for (int k = 0; k < 4; k++)
                {
                    int nx = cx + Dirs[k].X, ny = cy + Dirs[k].Y;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int nb = ny * w + nx;
                    if (!seen[nb] && test(t[nb])) { seen[nb] = true; cells.Add(nb); stack.Push(nb); }
                }
            }
            if (cells.Count < minArea) foreach (var c in cells) t[c] = repl(c);
        }
    }

    internal sealed class Noise
    {
        private readonly byte[] p = new byte[512];

        public Noise(uint seed)
        {
            uint a = seed;
            double Rnd()
            {
                unchecked
                {
                    a += 0x6D2B79F5;
                    uint t = (a ^ (a >> 15)) * (1 | a);
                    t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            }
            var perm = Enumerable.Range(0, 256).ToArray();
            for (int i = 255; i > 0; i--) { int j = (int)(Rnd() * (i + 1)); (perm[i], perm[j]) = (perm[j], perm[i]); }
            for (int i = 0; i < 512; i++) p[i] = (byte)perm[i & 255];
        }

        private static double Grad(int h, double x, double y) => (h & 7) switch
        {
            0 => x + y,
            1 => x - y,
            2 => -x + y,
            3 => -x - y,
            4 => x,
            5 => -x,
            6 => y,
            _ => -y,
        };

        private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        public double At(double x, double y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y), xx = xi & 255, yy = yi & 255;
            double xf = x - xi, yf = y - yi, u = Fade(xf), v = Fade(yf);
            int aa = p[p[xx] + yy], ab = p[p[xx] + yy + 1], ba = p[p[xx + 1] + yy], bb = p[p[xx + 1] + yy + 1];
            return Lerp(Lerp(Grad(aa, xf, yf), Grad(ba, xf - 1, yf), u), Lerp(Grad(ab, xf, yf - 1), Grad(bb, xf - 1, yf - 1), u), v);
        }

        public double Fbm(double x, double y, int octaves)
        {
            double sum = 0, amp = 1, norm = 0, f = 1;
            for (int o = 0; o < octaves; o++) { sum += amp * At(x * f, y * f); norm += amp; amp *= 0.5; f *= 2; }
            return sum / norm;
        }
    }
}
