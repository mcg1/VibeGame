namespace VibeGame.DesignTool;

public static class TerrainKind
{
    public const int Deep = 0, Shallow = 1, Sand = 2, Ground = 3, Rock = 4;
    public static readonly string[] Names = ["Deep water", "Water", "Sand", "Solid ground", "Mountains / rocks"];
}

/// <summary>
/// Draws 16x16 BGRA terrain tiles in code. Water and sand have 8 animation frames.
/// A port of the world map prototype (prototypes/worldmap.html).
/// </summary>
internal static class TerrainArt
{
    public const int TS = 16, Frames = 8;
    public const double WaterMs = 150, SandMs = 420;
    private const double Tau = Math.PI * 2;

    // N, E, S, W, NE, SE, SW, NW
    public static readonly (int X, int Y)[] Dirs = [(0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1)];

    public static double Hash2(int x, int y, int s)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + s * 1442695041;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            h ^= (int)((uint)h >> 16);
            return (uint)h / 4294967296.0;
        }
    }

    private static int Hi(double h, int n) => (int)(h * n);
    private static byte Clamp(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    private static void Put(byte[] o, int x, int y, Rgb c, double a = 1)
    {
        if (x < 0 || y < 0 || x >= TS || y >= TS) return;
        int i = (y * TS + x) * 4;
        if (a >= 1) { o[i] = Clamp(c.B); o[i + 1] = Clamp(c.G); o[i + 2] = Clamp(c.R); }
        else
        {
            o[i] = Clamp(o[i] + (c.B - o[i]) * a);
            o[i + 1] = Clamp(o[i + 1] + (c.G - o[i + 1]) * a);
            o[i + 2] = Clamp(o[i + 2] + (c.R - o[i + 2]) * a);
        }
        o[i + 3] = 255;
    }

    private static Rgb Add(Rgb c, int d) => (c.R + d, c.G + d, c.B + d);

    // Every wave term has an integer wavenumber over 16 px, so tiles join seamlessly and frames loop exactly.
    private static byte[] PaintWaves(TerrainSpec spec, int v, int f)
    {
        var o = new byte[TS * TS * 4];
        double ph = Tau * f / Frames;
        Rgb[] p = [spec.Dark, spec.Base, spec.Light, spec.Accent];
        for (int y = 0; y < TS; y++)
            for (int x = 0; x < TS; x++)
            {
                double l1 = Math.Sin(Tau * 2 * y / 16 + 1.5 * Math.Sin(Tau * x / 16 + ph) - ph);
                double l2 = Math.Sin(Tau * (x + y) / 16 + 2 * ph);
                double w = 0.78 * l1 + 0.22 * l2;
                Put(o, x, y, w > 0.92 ? p[3] : w > 0.5 ? p[2] : w < -0.6 ? p[0] : p[1]);
            }
        for (int i = 0; i < spec.Detail / 50; i++)
        {
            int gx = Hi(Hash2(v, i, 11), 16), gy = Hi(Hash2(v, i, 12), 16), gf = Hi(Hash2(v, i, 13), Frames);
            if (f == gf || f == (gf + 1) % Frames) Put(o, gx, gy, p[3], f == gf ? 1 : 0.6);
        }
        return o;
    }

    private static byte[] PaintRipples(TerrainSpec spec, int v, int f)
    {
        var o = new byte[TS * TS * 4];
        Rgb baseC = spec.Base, dk = spec.Dark, lt = spec.Light;
        int rippleVariants = spec.Detail * 8 / 100;
        for (int y = 0; y < TS; y++)
            for (int x = 0; x < TS; x++)
            {
                double h = Hash2(x, y, v * 7 + 3);
                Put(o, x, y, h < 0.09 ? dk : h > 0.93 ? lt : baseC);
                if (h > 0.992) Put(o, x, y, dk.Scaled(.84, .84, .84));
                if (v < rippleVariants)
                {
                    // Wind ripples crawling along the diagonal.
                    int warp = (int)Math.Floor(1.6 * Math.Sin(Tau * x / 16) + 0.5);
                    int pos = (((x + y + warp + f * 2) % 16) + 16) % 16;
                    if (pos < 2) Put(o, x, y, spec.Accent);
                    else if (pos == 2) Put(o, x, y, dk);
                }
            }
        if (f == Hi(Hash2(v, 3, 23), Frames)) Put(o, Hi(Hash2(v, 1, 21), 16), Hi(Hash2(v, 2, 22), 16), (255, 250, 225));
        return o;
    }

    private static byte[] PaintSpeckle(TerrainSpec spec, int v)
    {
        var o = new byte[TS * TS * 4];
        Rgb baseC = spec.Base, dk = spec.Dark, lt = spec.Light, bl = spec.Accent;
        int decorated = spec.Detail * 7 / 100;
        for (int y = 0; y < TS; y++)
            for (int x = 0; x < TS; x++)
            {
                double h = Hash2(x, y, v + 31);
                Put(o, x, y, h < 0.15 ? dk : h > 0.88 ? lt : baseC);
            }
        if (v >= 1 && v <= decorated)
        {
            if (v <= 4)
            {
                for (int k = 0; k < 2; k++)
                {
                    int tx = 2 + Hi(Hash2(v, k, 1), 12), ty = 3 + Hi(Hash2(v, k, 2), 11);
                    Put(o, tx, ty, bl); Put(o, tx, ty - 1, bl); Put(o, tx - 1, ty - 1, bl); Put(o, tx + 1, ty - 2, bl); Put(o, tx + 1, ty - 1, lt);
                }
            }
            else if (v <= 6)
            {
                int px = 2 + Hi(Hash2(v, 5, 1), 11), py = 2 + Hi(Hash2(v, 5, 2), 11);
                Put(o, px, py, (150, 146, 136)); Put(o, px + 1, py, (124, 120, 112)); Put(o, px, py + 1, (100, 96, 90));
            }
            else
            {
                int fx = 3 + Hi(Hash2(v, 6, 1), 10), fy = 4 + Hi(Hash2(v, 6, 2), 9);
                Rgb[] flowers = [(244, 222, 90), (240, 240, 240), (226, 130, 176)];
                Put(o, fx, fy + 1, bl);
                Put(o, fx, fy, flowers[Hi(Hash2(fx, fy, 9), 3)]);
            }
        }
        return o;
    }

    // Level 0..2 shifts the rock from brown foothills to snow-capped peaks.
    private static byte[] PaintBlocks(TerrainSpec spec, int v, int lvl)
    {
        var o = new byte[TS * TS * 4];
        int[] shift = lvl == 0 ? [-8, -16, -26] : lvl == 2 ? [26, 30, 40] : [0, 0, 0];
        Rgb Shift(Rgb c) => (c.R + shift[0], c.G + shift[1], c.B + shift[2]);
        Rgb face = Shift(spec.Base), litEdge = Shift(spec.Light), shadeEdge = Shift(spec.Dark);
        var snowLit = spec.Accent;
        var snowMid = spec.Accent.Scaled(.92, .92, .94);
        var snowShade = spec.Accent.Scaled(.8, .82, .86);
        for (int by = 0; by < 4; by++)
            for (int bx = 0; bx < 4; bx++)
            {
                int tone = new[] { -14, 0, 12 }[Hi(Hash2(bx, by, v * 13 + lvl * 5), 3)];
                bool snow = lvl == 2 && Hash2(bx, by, v + 99) > 0.72;
                for (int py = 0; py < 4; py++)
                    for (int px = 0; px < 4; px++)
                    {
                        bool lit = px == 0 || py == 0, shade = px == 3 || py == 3;
                        var c = Add(lit ? litEdge : shade ? shadeEdge : face, tone);
                        if (snow) c = lit ? snowLit : shade ? snowShade : snowMid;
                        Put(o, bx * 4 + px, by * 4 + py, c);
                    }
            }
        for (int i = 0; i < spec.Detail * 6 / 100; i++)
        {
            int x = Hi(Hash2(v, i, 41 + lvl), 16), y = Hi(Hash2(v, i, 51 + lvl), 16);
            if (Hash2(x, y, 61) > 0.4) Put(o, x, y, Add(shadeEdge, -18));
        }
        return o;
    }

    private static readonly Dictionary<(TerrainSpec, int, int), byte[]> BaseCache = [];

    /// <summary>Draws one tile for a terrain. <paramref name="v"/> is the variant; rock keeps its level in the high bits.</summary>
    public static byte[] PaintBase(TerrainSpec spec, int v, int f)
    {
        if (!spec.IsAnimated) f = 0;
        var key = (spec, v, f);
        if (!BaseCache.TryGetValue(key, out var o))
        {
            if (BaseCache.Count > 8000) BaseCache.Clear();
            o = spec.Generator switch
            {
                TileGenerators.Waves => PaintWaves(spec, v & 3, f),
                TileGenerators.Ripples => PaintRipples(spec, v & 7, f),
                TileGenerators.Blocks => PaintBlocks(spec, v & 7, Math.Min(v >> 3, 2)),
                _ => PaintSpeckle(spec, v & 7),
            };
            BaseCache[key] = o;
        }
        return o;
    }

    private record struct Profile(double B, double A1, double F1, double A2, double F2, double P1, double P2);

    private static readonly Dictionary<int, Profile> Profiles = new()
    {
        [TerrainKind.Shallow] = new(5.0, 1.6, 1, 1.0, 3, 0.5, 1.2),
        [TerrainKind.Sand] = new(4.2, 1.3, 1, 0.8, 3, 1.9, 0.4),
        [TerrainKind.Ground] = new(3.8, 1.2, 2, 0.9, 3, 0.2, 2.6),
        [TerrainKind.Rock] = new(4.6, 1.4, 1, 1.5, 2, 2.2, 0.9),
    };

    private static readonly Dictionary<int, bool[]> CovCache = [];

    // Where terrain u bleeds into a tile. Integer wavenumbers keep neighbouring tiles' edges aligned.
    private static bool[] Coverage(int u, int mask)
    {
        int key = u * 256 + mask;
        if (CovCache.TryGetValue(key, out var cov)) return cov;
        cov = new bool[TS * TS];
        var pr = Profiles[u];
        double Prof(int side, double p) =>
            pr.B + pr.A1 * Math.Sin(Tau * pr.F1 * p / 16 + pr.P1 + side * 1.7) + pr.A2 * Math.Sin(Tau * pr.F2 * p / 16 + pr.P2 + side * 0.9);
        double r = pr.B + 0.3;
        for (int y = 0; y < TS; y++)
            for (int x = 0; x < TS; x++)
            {
                double cx = x + 0.5, cy = y + 0.5;
                bool c = false;
                if ((mask & 1) != 0) c |= cy < Prof(0, cx);
                if ((mask & 2) != 0) c |= 16 - cx < Prof(1, cy);
                if ((mask & 4) != 0) c |= 16 - cy < Prof(2, cx);
                if ((mask & 8) != 0) c |= cx < Prof(3, cy);
                if ((mask & 16) != 0) c |= Math.Sqrt((16 - cx) * (16 - cx) + cy * cy) < r;
                if ((mask & 32) != 0) c |= Math.Sqrt((16 - cx) * (16 - cx) + (16 - cy) * (16 - cy)) < r;
                if ((mask & 64) != 0) c |= Math.Sqrt(cx * cx + (16 - cy) * (16 - cy)) < r;
                if ((mask & 128) != 0) c |= Math.Sqrt(cx * cx + cy * cy) < r;
                cov[y * TS + x] = c;
            }
        CovCache[key] = cov;
        return cov;
    }

    // Foam and wet sand where water meets land; widths pulse with the tide.
    private static void ShoreFx(byte[] o, bool[] cov, int f)
    {
        double tide = 0.5 + 0.5 * Math.Sin(Tau * f / Frames);
        double foamW = 1.0 + 1.8 * tide, wetW = 1.0 + 1.6 * (1 - tide);
        for (int y = 0; y < TS; y++)
            for (int x = 0; x < TS; x++)
            {
                int i = y * TS + x;
                bool covered = cov[i];
                double dm = 9;
                for (int dy = -3; dy <= 3; dy++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= TS || ny >= TS) continue;
                        if (cov[ny * TS + nx] != covered) dm = Math.Min(dm, Math.Sqrt(dx * dx + dy * dy));
                    }
                int p = i * 4;
                if (covered)
                {
                    if (dm <= wetW) { o[p] = Clamp(o[p] * 0.8); o[p + 1] = Clamp(o[p + 1] * 0.78); o[p + 2] = Clamp(o[p + 2] * 0.78); }
                }
                else if (dm <= foamW + 1 && Hash2(x, y, 5) < 0.88)
                {
                    Put(o, x, y, (238, 249, 252), dm <= foamW ? 0.85 : 0.35);
                }
            }
    }

    public static byte[] Compose(TerrainPalette palette, int t, int v, int variant, (int U, int Variant, int Mask)[] fringes, int f)
    {
        var baseTile = PaintBase(palette.Variants[t][variant].Spec, v, f);
        var o = (byte[])baseTile.Clone();
        var landCov = t <= TerrainKind.Shallow ? new bool[TS * TS] : null;
        bool anyLand = false;
        foreach (var (u, uv, mask) in fringes)
        {
            var cov = Coverage(u == TerrainKind.Deep ? TerrainKind.Shallow : u, mask);
            var src = PaintBase(palette.Variants[u][uv].Spec, u == TerrainKind.Sand ? 7 : 0, u <= TerrainKind.Shallow ? f : 0);
            for (int i = 0; i < TS * TS; i++)
            {
                if (!cov[i]) continue;
                int p = i * 4;
                o[p] = src[p]; o[p + 1] = src[p + 1]; o[p + 2] = src[p + 2]; o[p + 3] = 255;
                if (landCov is not null && u >= TerrainKind.Sand) { landCov[i] = true; anyLand = true; }
            }
            if (t < TerrainKind.Sand) continue;
            double k = u == TerrainKind.Rock ? 0.6 : 0.84;
            for (int y = 0; y < TS; y++)
                for (int x = 0; x < TS; x++)
                {
                    int i = y * TS + x;
                    if (!cov[i]) continue;
                    bool edge = (x > 0 && !cov[i - 1]) || (x < TS - 1 && !cov[i + 1]) || (y > 0 && !cov[i - TS]) || (y < TS - 1 && !cov[i + TS]);
                    if (!edge) continue;
                    o[i * 4] = Clamp(o[i * 4] * k); o[i * 4 + 1] = Clamp(o[i * 4 + 1] * k); o[i * 4 + 2] = Clamp(o[i * 4 + 2] * k);
                }
        }
        if (anyLand) ShoreFx(o, landCov!, f);
        return o;
    }
}
