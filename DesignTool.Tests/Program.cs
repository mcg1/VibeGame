using System.IO;
using System.Text.Json;
using VibeGame.DesignTool;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static DesignDocument BareDesign()
{
    var design = DesignDocument.CreateInitial();
    design.Zones.Clear();
    foreach (var extra in design.Terrains.Where(t => t.Name is "Lava" or "Red sand").ToList()) design.Terrains.Remove(extra);
    return design;
}

static void CheckZoneEdges(TerrainWorld world, TerrainPalette palette, IReadOnlyList<Zone> zones)
{
    var map = world.Zones!;
    for (int i = 0; i < map.Length; i++)
    {
        var terrain = palette.Variants[world.T[i]][world.Variant[i]];
        void CheckNeighbor(int next)
        {
            if (map[next] != map[i])
                Check(terrain.IsFlat || ZoneMap.Allows(zones[map[next]], terrain.Name),
                    $"Non-flat terrain '{terrain.Name}' must not meet a zone that disallows it.");
        }
        if (i % world.W > 0) CheckNeighbor(i - 1);
        if (i % world.W + 1 < world.W) CheckNeighbor(i + 1);
        if (i >= world.W) CheckNeighbor(i - world.W);
        if (i + world.W < map.Length) CheckNeighbor(i + world.W);
    }
}

var newDesign = DesignDocument.CreateInitial();
Check(newDesign.Validate() is null && newDesign.Zones.Count == 2, "A new design should be valid and have its starting zones.");
var newPalette = TerrainPalette.FromTerrains(newDesign.Terrains);
CheckZoneEdges(TerrainWorld.Generate(new TerrainOptions("ironhold", 144, 90, 0.24, 0.12, 0.22, 22,
    newPalette.MinHubDistance, newPalette, newDesign.Zones, Resources: [.. newDesign.Resources])), newPalette, newDesign.Zones);

var legacyWater = JsonSerializer.Deserialize<Terrain>("""{"Name":"Water","Generator":"Waves"}""")!;
var legacySand = JsonSerializer.Deserialize<Terrain>("""{"Name":"Sand","Generator":"Ripples"}""")!;
Check(!legacyWater.IsFlat && legacySand.IsFlat, "Legacy terrains must infer flatness from their generators.");
var explicitFlat = JsonSerializer.Deserialize<Terrain>("""{"Name":"Water","IsFlat":true,"Generator":"Waves"}""")!;
Check(explicitFlat.IsFlat && JsonSerializer.Deserialize<Terrain>(JsonSerializer.Serialize(explicitFlat))!.IsFlat,
    "Explicit flatness must override the generator and round trip.");

var zonedDesign = BareDesign();
zonedDesign.Zones.Add(new Zone { Name = "Home", Terrains = "Solid ground, Water", MinPercent = 30 });
zonedDesign.Zones.Add(new Zone { Name = "Outer", Terrains = "Sand, Mountains / rocks", MinHubDistance = 10, MinPercent = 20, MinCount = 2 });
Check(zonedDesign.Validate() is null, "Zone definitions should validate.");
var zonePalette = TerrainPalette.FromTerrains(zonedDesign.Terrains);
var smoothZones = new[]
{
    new Zone { Name = "Home", Terrains = "Solid ground", MinPercent = 20 },
    new Zone { Name = "Outer", Terrains = "Sand", MinHubDistance = 8, MinPercent = 20 }
};
int lowRegions = 0, highRegions = 0, lowTiles = 0, highTiles = 0;
foreach (string smoothSeed in new[] { "ironhold", "dunes", "zone-3", "zone-4", "zone-5", "zone-6" })
{
    var smoothOptions = new TerrainOptions(smoothSeed, 96, 60, 0.24, 0.12, 0.22, 22,
        zonePalette.MinHubDistance, zonePalette, smoothZones);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var low = TerrainWorld.Generate(smoothOptions with { ZoneSmoothness = 0 }, timeout.Token);
    var high = TerrainWorld.Generate(smoothOptions with { ZoneSmoothness = 100 }, timeout.Token);
    if (smoothSeed == "ironhold")
    {
        var repeatLow = TerrainWorld.Generate(smoothOptions with { ZoneSmoothness = 0 }, timeout.Token);
        Check(low.Zones!.SequenceEqual(repeatLow.Zones!) && low.ZoneAttempt == repeatLow.ZoneAttempt,
            "Zone smoothness must remain deterministic for a seed.");
    }
    foreach (var world in new[] { low, high })
    {
        var map = world.Zones!;
        var hub = world.Hub!.Value;
        Check(map.Count(z => z == 1) >= Math.Ceiling(map.Length * 0.20) &&
            Enumerable.Range(0, map.Length).Where(i => map[i] == 1).All(i =>
                Math.Sqrt(Math.Pow(i % world.W - hub.X, 2) + Math.Pow(i / world.W - hub.Y, 2)) >= 8),
            "Zone smoothness must not weaken area or hub-distance requirements.");
    }
    lowRegions += ZoneMap.RegionCounts(low.Zones!, low.W, low.H, smoothZones.Length)[1];
    highRegions += ZoneMap.RegionCounts(high.Zones!, high.W, high.H, smoothZones.Length)[1];
    lowTiles += low.Zones!.Count(z => z == 1);
    highTiles += high.Zones!.Count(z => z == 1);
}
Check(lowRegions > highRegions && (long)lowTiles * highRegions < (long)highTiles * lowRegions,
    $"Lower smoothness should produce more, smaller regions across seeds (low {lowRegions}, high {highRegions}).");
foreach (string scaleSeed in new[] { "ironhold", "dunes", "zone-3" })
{
    var scaleOptions = new TerrainOptions(scaleSeed, 144, 90, 0.24, 0.12, 0.22, 22,
        zonePalette.MinHubDistance, zonePalette, smoothZones);
    int Regions(int smoothness)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var world = TerrainWorld.Generate(scaleOptions with { ZoneSmoothness = smoothness }, timeout.Token);
        return ZoneMap.RegionCounts(world.Zones!, world.W, world.H, smoothZones.Length)[1];
    }
    int small = Regions(0), medium = Regions(50), large = Regions(100);
    Check(small >= 2 * medium && medium >= 2 * large,
        $"Zone smoothness should span clearly different zone sizes ({scaleSeed}: {small}, {medium}, {large}).");
}
var midpointOptions = new TerrainOptions("ironhold", 96, 60, 0.24, 0.12, 0.22, 22,
    zonePalette.MinHubDistance, zonePalette, smoothZones);
var midpoint = TerrainWorld.Generate(midpointOptions);
var explicitMidpoint = TerrainWorld.Generate(midpointOptions with { ZoneSmoothness = 50 });
Check(midpoint.Zones!.SequenceEqual(explicitMidpoint.Zones!) && midpoint.T.SequenceEqual(explicitMidpoint.T),
    "The default smoothness must preserve the midpoint generation.");
using (var strictTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
    foreach (int smoothness in new[] { 0, 100 })
    {
        var strict = TerrainWorld.Generate(midpointOptions with { Zones = zonedDesign.Zones, ZoneSmoothness = smoothness }, strictTimeout.Token);
        Check(ZoneMap.RegionCounts(strict.Zones!, strict.W, strict.H, zonedDesign.Zones.Count)[1] >= 2,
            "Zone smoothness must not weaken minimum region counts.");
    }
try
{
    TerrainWorld.Generate(new TerrainOptions("invalid", 64, 40, 0.2, 0.1, 0.2, 22, ZoneSmoothness: 101));
    throw new Exception("Invalid zone smoothness must be rejected.");
}
catch (ArgumentOutOfRangeException) { }
var reclaimedMap = new[] { 1, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
var reclaimed = ZoneSearch.ReclaimedLayouts(reclaimedMap, 8, 3, 2,
    map => map.Count(x => x == 1) >= 4 && ZoneMap.RegionCounts(map, 8, 3, 2)[1] >= 1,
    CancellationToken.None).ToArray();
Check(reclaimed.Length == 2 && reclaimed[1][0] == 0 && reclaimed[1].Count(x => x == 1) == 4 &&
    reclaimedMap[0] == 1, "Reclamation must remove whole smallest blobs without violating earlier zone minimums.");
var orderedMap = new[] { 1, 0, 1, 1, 0, 1, 1, 1 };
var removalSizes = ZoneSearch.ReclaimedLayouts(orderedMap, 8, 1, 2,
    map => map.Any(x => x == 1), CancellationToken.None)
    .Select(map => orderedMap.Count(x => x == 1) - map.Count(x => x == 1)).ToArray();
Check(removalSizes.SequenceEqual(removalSizes.Order()), "Blob-removal combinations must be tried in size order.");
var retryZones = new[]
{
    new Zone { Name = "Home", Terrains = "Solid ground" },
    new Zone { Name = "Outer", Terrains = "Sand", MinPercent = 10 }
};
var retryA = ZoneSearch.Generate(48, 32, (24, 16), retryZones, zonePalette, 123, 16,
    CancellationToken.None, (_, attempt) => attempt > 0);
var retryB = ZoneSearch.Generate(48, 32, (24, 16), retryZones, zonePalette, 123, 16,
    CancellationToken.None, (_, attempt) => attempt > 0);
Check(retryA.Attempt == 1 && retryA.Attempt == retryB.Attempt && retryA.Map.SequenceEqual(retryB.Map),
    "Exhausted seed attempts must retry reproducibly with the next seed.");
using (var cancelSearch = new CancellationTokenSource())
{
    cancelSearch.CancelAfter(TimeSpan.FromMilliseconds(200));
    try
    {
        ZoneSearch.Generate(48, 32, (24, 16), retryZones, zonePalette, 123, 16,
            cancelSearch.Token, (_, _) => false);
        throw new Exception("An unsuccessful search must be cancellable.");
    }
    catch (OperationCanceledException) { }
}
foreach (string zoneSeed in new[] { "ironhold", "dunes", "zone-3" })
{
    var zoneOptions = new TerrainOptions(zoneSeed, 96, 60, 0.24, 0.12, 0.22, 22,
        zonePalette.MinHubDistance, zonePalette, zonedDesign.Zones);
    var zoned = TerrainWorld.Generate(zoneOptions);
    var again = TerrainWorld.Generate(zoneOptions);
    CheckZoneEdges(zoned, zonePalette, zonedDesign.Zones);
    Check(zoned.Zones is not null && zoned.Zones.SequenceEqual(again.Zones!) &&
        zoned.T.SequenceEqual(again.T) && zoned.ZoneAttempt == again.ZoneAttempt, "Zones and retries must be reproducible.");
    var zoneMap = zoned.Zones!;
    var regionCounts = ZoneMap.RegionCounts(zoneMap, zoned.W, zoned.H, zonedDesign.Zones.Count);
    for (int z = 0; z < zonedDesign.Zones.Count; z++)
    {
        var rule = zonedDesign.Zones[z];
        Check(zoneMap.Count(x => x == z) >= Math.Ceiling(zoneMap.Length * rule.MinPercent / 100.0), "Zone area must meet its combined minimum.");
        Check(regionCounts[z] >= rule.MinCount, "Zone must meet its minimum connected region count.");
    }
    var sharedZones = new[]
    {
        new Zone { Name = "Home", Terrains = "Solid ground, Water" },
        new Zone { Name = "Other", Terrains = "Sand, Water" }
    };
    bool sharedWaterAtBorder = false;
    foreach (string sharedSeed in new[] { "ironhold", "dunes", "zone-3" })
    {
        var world = TerrainWorld.Generate(new TerrainOptions(sharedSeed, 96, 60, 0.5, 0.12, 0.22, 22,
            zonePalette.MinHubDistance, zonePalette, sharedZones));
        CheckZoneEdges(world, zonePalette, sharedZones);
        var map = world.Zones!;
        for (int i = 0; i < map.Length; i++)
            if (world.T[i] <= TerrainKind.Shallow &&
                ((i % world.W + 1 < world.W && map[i] != map[i + 1]) ||
                 (i + world.W < map.Length && map[i] != map[i + world.W])))
                sharedWaterAtBorder = true;
    }
    Check(sharedWaterAtBorder, "Non-flat water allowed by both zones should be able to reach their boundary.");

    var flatWaterDesign = BareDesign();
    flatWaterDesign.Terrains.Single(t => t.Name == "Water").IsFlat = true;
    var flatWaterPalette = TerrainPalette.FromTerrains(flatWaterDesign.Terrains);
    var exclusiveWaterZones = new[]
    {
        new Zone { Name = "Home", Terrains = "Solid ground, Water" },
        new Zone { Name = "Other", Terrains = "Sand" }
    };
    bool flatWaterAtBorder = false;
    foreach (string flatSeed in new[] { "ironhold", "dunes", "zone-3" })
    {
        var world = TerrainWorld.Generate(new TerrainOptions(flatSeed, 96, 60, 0.5, 0.12, 0.22, 22,
            flatWaterPalette.MinHubDistance, flatWaterPalette, exclusiveWaterZones));
        CheckZoneEdges(world, flatWaterPalette, exclusiveWaterZones);
        var map = world.Zones!;
        for (int i = 0; i < map.Length; i++)
            if (world.T[i] <= TerrainKind.Shallow &&
                ((i % world.W + 1 < world.W && map[i] != map[i + 1]) ||
                 (i + world.W < map.Length && map[i] != map[i + world.W])))
                flatWaterAtBorder = true;
    }
    Check(flatWaterAtBorder, "Marking water flat must allow it at a boundary even when the other zone disallows it.");
    var volcanoDesign = BareDesign();
    volcanoDesign.Terrains.Add(Terrain.FromPreset(TerrainPresets.Get("Lava")));
    volcanoDesign.Terrains.Add(Terrain.FromPreset(TerrainPresets.Get("Red sand")));
    var volcanoPalette = TerrainPalette.FromTerrains(volcanoDesign.Terrains);
    var volcanoZones = new[]
    {
        new Zone { Name = "Basic", Terrains = "Solid ground, Sand, Mountains / rocks, Water" },
        new Zone { Name = "Lava", Terrains = "Lava, Red sand, Mountains / rocks", MinHubDistance = 40, MinPercent = 10 }
    };
    var volcano = TerrainWorld.Generate(new TerrainOptions("ironhold", 96, 60, 0.24, 0.12, 0.22, 22,
        volcanoPalette.MinHubDistance, volcanoPalette, volcanoZones));
    CheckZoneEdges(volcano, volcanoPalette, volcanoZones);
    try
    {
        var incompatibleZones = new[]
        {
            new Zone { Name = "Land", Terrains = "Solid ground", MinPercent = 20 },
            new Zone { Name = "Ocean", Terrains = "Water", MinPercent = 20 }
        };
        TerrainWorld.Generate(new TerrainOptions("ironhold", 96, 60, 0.3, 0.12, 0.22, 22,
            zonePalette.MinHubDistance, zonePalette, incompatibleZones));
        throw new Exception("Incompatible zone boundaries must not produce an invalid map.");
    }
    catch (InvalidOperationException ex) { Check(ex.Message.Contains("zone-boundary"), "Boundary failures should be explained."); }

    for (int i = 0; i < zoneMap.Length; i++)
    {
        var rule = zonedDesign.Zones[zoneMap[i]];
        var terrain = zonePalette.Variants[zoned.T[i]][zoned.Variant[i]];
        Check(ZoneMap.Allows(rule, terrain.Name), "Every terrain must be permitted by its zone.");
        var hub = zoned.Hub!.Value;
        Check(Math.Sqrt(Math.Pow(i % zoned.W - hub.X, 2) + Math.Pow(i / zoned.W - hub.Y, 2)) >= rule.MinHubDistance,
            "Every zone tile must respect the zone's hub distance.");
        if (zoned.T[i] == TerrainKind.Deep)
        {
            if (i % zoned.W > 0) Check(zoned.T[i - 1] < TerrainKind.Sand, "Deep water must not touch land.");
            if (i % zoned.W + 1 < zoned.W) Check(zoned.T[i + 1] < TerrainKind.Sand, "Deep water must not touch land.");
            if (i >= zoned.W) Check(zoned.T[i - zoned.W] < TerrainKind.Sand, "Deep water must not touch land.");
            if (i + zoned.W < zoneMap.Length) Check(zoned.T[i + zoned.W] < TerrainKind.Sand, "Deep water must not touch land.");
        }
    }
}
zonedDesign.Zones[1].Terrains = "Unknown";
Check(zonedDesign.Validate() is not null, "Unknown zone terrain must be rejected.");
zonedDesign.Zones[1].Terrains = "Sand";
zonedDesign.Zones[1].MinPercent = 80;
Check(zonedDesign.Validate() is not null, "Overcommitted zone percentages must be rejected.");
zonedDesign.Zones[1].MinPercent = 20;
zonedDesign.Zones[0].MinHubDistance = 500;
try
{
    TerrainWorld.Generate(new TerrainOptions("impossible", 64, 40, 0.24, 0.12, 0.22, 22,
        zonePalette.MinHubDistance, zonePalette, zonedDesign.Zones));
    throw new Exception("Impossible zone requirements must fail.");
}
catch (InvalidOperationException) { }
var noHubZone = new Zone { Name = "Sand only", Terrains = "Sand" };
try
{
    TerrainWorld.Generate(new TerrainOptions("no-hub", 64, 40, 0.24, 0.12, 0.22, 22,
        zonePalette.MinHubDistance, zonePalette, [noHubZone]));
    throw new Exception("A zone without buildable hub terrain must fail.");
}
catch (InvalidOperationException) { }

var ruledTerrains = BareDesign().Terrains.ToList();
var redSand = Terrain.FromPreset(TerrainPresets.Get("Red sand"));
redSand.NotNextTo = "Water";
ruledTerrains.Add(redSand);
var lava = Terrain.FromPreset(TerrainPresets.Get("Lava"));
lava.OnlyOn = "Red sand";
ruledTerrains.Add(lava);
var ruledPalette = TerrainPalette.FromTerrains(ruledTerrains);
var ruledWorld = TerrainWorld.Generate(new TerrainOptions("ironhold", 144, 90, 0.3, 0.2, 0.3, 22,
    ruledPalette.MinHubDistance, ruledPalette));
var ruledZone = new Zone { Name = "All", Terrains = string.Join(", ", ruledTerrains.Select(t => t.Name)) };
var zonedRulesWorld = TerrainWorld.Generate(new TerrainOptions("ironhold", 144, 90, 0.3, 0.2, 0.3, 22,
    ruledPalette.MinHubDistance, ruledPalette, [ruledZone]));
Check(Enumerable.Range(0, zonedRulesWorld.T.Length).Any(i =>
    ruledPalette.Variants[zonedRulesWorld.T[i]][zonedRulesWorld.Variant[i]].Name == "Lava"),
    "Terrain overlays must still be placed in zones that allow them.");
var restrictedZones = new[]
{
    new Zone { Name = "Home", Terrains = "Solid ground", MinPercent = 25 },
    new Zone { Name = "Desert", Terrains = "Sand, Red sand, Lava", MinHubDistance = 10, MinPercent = 25 }
};
var restrictedRulesWorld = TerrainWorld.Generate(new TerrainOptions("ironhold", 144, 90, 0.3, 0.2, 0.3, 22,
    ruledPalette.MinHubDistance, ruledPalette, restrictedZones));
CheckZoneEdges(restrictedRulesWorld, ruledPalette, restrictedZones);
for (int i = 0; i < restrictedRulesWorld.T.Length; i++)
    Check(ZoneMap.Allows(restrictedZones[restrictedRulesWorld.Zones![i]],
        ruledPalette.Variants[restrictedRulesWorld.T[i]][restrictedRulesWorld.Variant[i]].Name),
        "Terrain placement rules must not move terrain into a disallowed zone.");
var basePalette = TerrainPalette.FromTerrains(ruledTerrains.Where(t => t != lava));
var baseWorld = TerrainWorld.Generate(new TerrainOptions("ironhold", 144, 90, 0.3, 0.2, 0.3, 22,
    basePalette.MinHubDistance, basePalette));
string TerrainName(int i) => ruledPalette.Variants[ruledWorld.T[i]][ruledWorld.Variant[i]].Name;
Check(Enumerable.Range(0, ruledWorld.T.Length).Any(i => TerrainName(i) == "Lava"), "Lava should be placed on red sand.");
for (int i = 0; i < ruledWorld.T.Length; i++)
{
    if (TerrainName(i) == "Lava")
        Check(basePalette.Variants[baseWorld.T[i]][baseWorld.Variant[i]].Name == "Red sand", "Lava must replace red sand.");
    if (TerrainName(i) != "Red sand") continue;
    if (i % ruledWorld.W + 1 < ruledWorld.W) Check(TerrainName(i + 1) != "Water", "Red sand must not touch water.");
    if (i % ruledWorld.W > 0) Check(TerrainName(i - 1) != "Water", "Red sand must not touch water.");
    if (i >= ruledWorld.W) Check(TerrainName(i - ruledWorld.W) != "Water", "Red sand must not touch water.");
    if (i + ruledWorld.W < ruledWorld.T.Length) Check(TerrainName(i + ruledWorld.W) != "Water", "Red sand must not touch water.");
}
var invalidRules = BareDesign();
invalidRules.Terrains[0].OnlyOn = "missing";
Check(invalidRules.ValidateTerrainRules() is not null, "Unknown rule references must be rejected.");
invalidRules.Terrains[0].OnlyOn = "Sand";
invalidRules.Terrains[1].OnlyOn = "Solid ground";
Check(invalidRules.ValidateTerrainRules() is not null, "Circular placement rules must be rejected.");
lava.MinHubDistance = 500;
var impossiblePalette = TerrainPalette.FromTerrains(ruledTerrains);
try
{
    TerrainWorld.Generate(new TerrainOptions("ironhold", 64, 40, 0.3, 0.2, 0.3, 22,
        impossiblePalette.MinHubDistance, impossiblePalette));
    throw new Exception("Impossible placement should report failure.");
}
catch (InvalidOperationException ex) { Check(ex.Message.Contains("Lava"), "The failure should identify the terrain."); }

var terrainRows = BareDesign().Terrains.ToList();
foreach (string preset in new[] { "Snow", "Lava", "Red sand", "Basalt" })
{
    var terrain = Terrain.FromPreset(TerrainPresets.Get(preset));
    terrain.MinHubDistance = 10;
    terrainRows.Add(terrain);
}
var palette = TerrainPalette.From(terrainRows.Select(t => (t.Name, t.ToSpec(), t.MinHubDistance)));
var options = new TerrainOptions("ironhold", 144, 90, 0.3, 0.2, 0.3, 22, palette.MinHubDistance, palette);
var generated = TerrainWorld.Generate(options);
var repeated = TerrainWorld.Generate(options);
var unzonedSmoothness = TerrainWorld.Generate(options with { ZoneSmoothness = 0 });
Check(generated.T.SequenceEqual(unzonedSmoothness.T) && generated.Variant.SequenceEqual(unzonedSmoothness.Variant),
    "Zone smoothness must not change maps without zones.");
Check(generated.T.SequenceEqual(repeated.T) && generated.Variant.SequenceEqual(repeated.Variant),
    "Terrain regions must be reproducible for a seed.");
foreach (int kind in new[] { TerrainKind.Shallow, TerrainKind.Sand, TerrainKind.Ground, TerrainKind.Rock })
{
    var indices = Enumerable.Range(0, generated.T.Length)
        .Where(i => generated.T[i] == kind && generated.Variant[i] == 1).ToArray();
    Check(indices.Length > 0, $"The added {palette.Variants[kind][1].Name} terrain should appear.");
    var hub = generated.Hub!.Value;
    Check(indices.All(i => Math.Sqrt(Math.Pow(i % generated.W - hub.X, 2) + Math.Pow(i / generated.W - hub.Y, 2)) >= 10),
        $"The added {palette.Variants[kind][1].Name} terrain must respect its hub distance.");
}
terrainRows.Single(t => t.Name == "Water").MinHubDistance = 50;
terrainRows.Single(t => t.Name == "Lava").MinHubDistance = 0;
var restrictedPalette = TerrainPalette.From(terrainRows.Select(t => (t.Name, t.ToSpec(), t.MinHubDistance)));
var restricted = TerrainWorld.Generate(options with { MinHubDistance = restrictedPalette.MinHubDistance, Palette = restrictedPalette });
var restrictedHub = restricted.Hub!.Value;
Check(Enumerable.Range(0, restricted.T.Length).Any(i =>
    restricted.T[i] == TerrainKind.Shallow && restricted.Variant[i] == 1 &&
    Math.Sqrt(Math.Pow(i % restricted.W - restrictedHub.X, 2) + Math.Pow(i / restricted.W - restrictedHub.Y, 2)) < 50),
    "An unrestricted additional terrain must be allowed inside the primary terrain's exclusion zone.");
// Terrain amounts and patch sizes, resources and enemy routes.
var featureDesign = BareDesign();
Check(featureDesign.Validate() is null && featureDesign.Resources.Count == 2, "Initial resources should validate.");
TerrainWorld Featured(DesignDocument design, string seed, int routeWidth = 2, IReadOnlyList<Zone>? zones = null)
{
    var tiles = TerrainPalette.FromTerrains(design.Terrains);
    return TerrainWorld.Generate(new TerrainOptions(seed, 144, 90, 0.24, 0.12, 0.22, 22, tiles.MinHubDistance, tiles, zones,
        Resources: [.. design.Resources], RouteWidth: routeWidth));
}
int Count(TerrainWorld map, int kind) => map.T.Count(t => t == kind);
var baseline = Featured(featureDesign, "ironhold");
featureDesign.Terrains.Single(t => t.Name == "Mountains / rocks").Amount = 35;
Check(Count(Featured(featureDesign, "ironhold"), TerrainKind.Rock) > 2 * Count(baseline, TerrainKind.Rock),
    "Raising a terrain's amount should raise its share of the map.");
featureDesign.Terrains.Single(t => t.Name == "Mountains / rocks").Amount = 12;
featureDesign.Terrains.Single(t => t.Name == "Water").PatchSize = 60;
Check(!Featured(featureDesign, "ironhold").T.SequenceEqual(baseline.T), "Patch size should change the layout.");
featureDesign.Terrains.Single(t => t.Name == "Water").PatchSize = 22;

var amountDesign = BareDesign();
amountDesign.Terrains.Add(Terrain.FromPreset(TerrainPresets.Get("Lava")));
amountDesign.Terrains.Single(t => t.Name == "Lava").Amount = 60;
amountDesign.Terrains.Single(t => t.Name == "Water").Amount = 5;
var amountZones = new[]
{
    new Zone { Name = "Home", Terrains = "Solid ground, Sand, Water" },
    new Zone { Name = "Fire", Terrains = "Sand, Lava", MinHubDistance = 30, MinPercent = 15 }
};
var zonedAmounts = Featured(amountDesign, "ironhold", 0, amountZones);
double LiquidShare(int zone) => (double)Enumerable.Range(0, zonedAmounts.T.Length)
    .Count(i => zonedAmounts.Zones![i] == zone && zonedAmounts.T[i] <= TerrainKind.Shallow) /
    zonedAmounts.Zones!.Count(z => z == zone);
Check(LiquidShare(1) > 0.3 && LiquidShare(0) < 0.15, $"Each zone should take amounts from its own terrains ({LiquidShare(0)}, {LiquidShare(1)}).");

foreach (string resourceSeed in new[] { "ironhold", "dunes", "zone-3" })
{
    var map = Featured(featureDesign, resourceSeed);
    var again = Featured(featureDesign, resourceSeed);
    Check(map.Resource.SequenceEqual(again.Resource), "Resources must be reproducible for a seed.");
    var tiles = TerrainPalette.FromTerrains(featureDesign.Terrains);
    var hub = map.Hub!.Value;
    for (int i = 0; i < map.T.Length; i++)
        if (map.Resource[i] != 0)
            Check(ZoneMap.Allows(new Zone { Terrains = featureDesign.Resources[map.Resource[i] - 1].Terrains },
                tiles.Variants[map.T[i]][map.Variant[i]].Name), "Resources must only spawn on their terrains.");
    Check(map.Resources.All(r => r.Placed > 0 && r.StartingPlaced), "Each resource should have sites and a starting site.");
    Check(map.Routes!.AllOpen, "Every map edge should have a route to the hub.");
}
featureDesign.Resources[0].StartingSite = false;
featureDesign.Resources[0].MinHubDistance = 40;
var distant = Featured(featureDesign, "ironhold");
Check(Enumerable.Range(0, distant.T.Length).Where(i => distant.Resource[i] == 1).All(i =>
    Math.Sqrt(Math.Pow(i % distant.W - distant.Hub!.Value.X, 2) + Math.Pow(i / distant.W - distant.Hub!.Value.Y, 2)) >= 40),
    "Resources must respect their hub distance.");

// A ring of water cuts the hub off until a path is cleared through it.
{
    const int size = 40;
    var tiles = Enumerable.Repeat((byte)TerrainKind.Ground, size * size).ToArray();
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            if (Math.Max(Math.Abs(x - 20), Math.Abs(y - 20)) is >= 10 and <= 12) tiles[y * size + x] = TerrainKind.Shallow;
    var routePalette = TerrainPalette.FromTerrains(BareDesign().Terrains);
    var opened = RouteCheck.Apply(tiles, new int[size * size], new byte[size * size], size, size, (20, 20), 3,
        routePalette, null, null, CancellationToken.None);
    Check(opened.AllOpen && opened.Carved.Count > 0 && opened.Carved.All(i => tiles[i] == TerrainKind.Ground),
        "Blocked edges should be opened by clearing passable terrain.");
}

var iconSvg = IconGenerator.ToSvg("""{"shapes":[{"d":"M 8 8 L 56 8 L 32 56 Z","fill":"#A8552F","stroke":"#1B1B22","strokeWidth":2.5}]}""");
Check(MaterialIcon.TryParse(iconSvg, out var iconImage, out _) && iconImage!.Width == 64 && iconImage.Height == 64,
    "A generated icon should render on the 64 x 64 grid.");
foreach (var badReply in new[] { "nonsense", """{"shapes":[]}""",
    """{"shapes":[{"d":"M 0 0 X 5","fill":"#000000","stroke":"none","strokeWidth":0}]}""",
    """{"shapes":[{"d":"M 0 0 L 5 5","fill":"red","stroke":"none","strokeWidth":0}]}""" })
    try
    {
        IconGenerator.ToSvg(badReply);
        throw new Exception($"An unusable icon reply must be rejected: {badReply}");
    }
    catch (InvalidDataException) { }
Check(IconGenerator.FromClaudeCode("""{"type":"result","is_error":false,"structured_output":{"shapes":[{"d":"M 8 8 L 56 8 L 32 56 Z","fill":"#A8552F","stroke":"#1B1B22","strokeWidth":2.5}]}}""") == iconSvg,
    "The icon must be read from Claude Code's result.");
foreach (var badOutput in new[] { "not json", """{"is_error":true,"result":"Not logged in"}""", """{"is_error":false,"result":"hi"}""" })
    try
    {
        IconGenerator.FromClaudeCode(badOutput);
        throw new Exception($"A Claude Code result without an icon must be rejected: {badOutput}");
    }
    catch (InvalidDataException) { }
var iconDesign = BareDesign();
iconDesign.Materials[0].Icon = iconSvg;
Check(iconDesign.Validate() is null, "A material with a generated icon should validate.");
var iconJson = iconDesign.Files().Single(f => f.Name == "materials.json").Json;
Check(iconJson.Contains("<svg") && JsonSerializer.Deserialize<List<Material>>(iconJson, DesignDocument.JsonOptions)![0].Icon == iconSvg,
    "Material icons must be saved readably and round trip.");
iconDesign.Materials[0].Icon = "<svg/>";
Check(iconDesign.Validate() is not null, "Unusable material icons must be rejected.");
iconDesign.Materials[0].Icon = "";

iconDesign.RefreshRawFlags();
var gear = iconDesign.Materials.Single(m => m.Name == "Gear");
Check(iconDesign.Materials[0].IsRaw && !gear.IsRaw, "Raw flags must follow the raw resource list.");
iconDesign.SetRaw(gear, true);
Check(gear.IsRaw && iconDesign.RawResource("Gear") is not null && iconDesign.Validate() is null,
    "Marking a material raw should add valid spawn settings.");
iconDesign.SetRaw(gear, false);
Check(!gear.IsRaw && iconDesign.RawResource("Gear") is null, "Unmarking a raw material should remove its spawn settings.");
iconDesign.Materials[0].Name = "Charcoal";
Check(iconDesign.RenameMaterial(iconDesign.Materials[0], "Coal") && iconDesign.RawResource("Charcoal") is not null &&
    iconDesign.Processes[0].Inputs == "Charcoal:1; Iron Ore:2" && iconDesign.Validate() is null,
    "Renaming a material must update its raw resource and recipes.");
iconDesign.Materials[0].Name = "Gear";
Check(!iconDesign.RenameMaterial(iconDesign.Materials[0], "Charcoal") && iconDesign.RawResource("Charcoal") is not null,
    "Renaming onto another material must change nothing.");

Check(IconGenerator.StylePrompt.StartsWith(ArtStyle.Shared) && BuildingArtGenerator.StylePrompt.StartsWith(ArtStyle.Shared),
    "Icons and buildings must be drawn in the same style.");

var artReply = """
    {"layers":[{"name":"rotor","shapes":[{"d":"M 64 20 L 74 70 L 54 70 Z","fill":"#8890A0","stroke":"#1B1B22","strokeWidth":3}],
        "motions":[{"type":"spin","when":"working","period":2,"x":64,"y":64,"amount":360,"colors":[]},
                   {"type":"colour","when":"idle","period":1,"x":0,"y":0,"amount":0,"colors":["#FF0000","#400000"]}]}]}
    """;
var art = BuildingArtGenerator.ToArt(artReply, 2, 2);
Check(art.Width == 128 && art.Height == 128 && art.Layers[0].Motions[0].Colors is null && BuildingArtView.TryCreate(art, out _, out _),
    "Generated art should fit the footprint and render.");
var quarter = LayerPose.At(art.Layers[0].Motions, 0.5, true);
var tip = quarter.Transform.Transform(new System.Windows.Point(64, 20));
Check(Math.Abs(tip.X - 108) < 0.01 && Math.Abs(tip.Y - 64) < 0.01 && quarter.Color is null,
    "A spin must turn about its pivot while working.");
var resting = LayerPose.At(art.Layers[0].Motions, 0.5, false);
Check(resting.Transform.IsIdentity && resting.Color == "#400000", "Idle motions must replace working ones.");
var artDesign = BareDesign();
artDesign.Buildings.Single(b => b.Name == "Mine").Art = art;
var artJson = artDesign.Files().Single(f => f.Name == "buildings.json").Json;
var artBack = JsonSerializer.Deserialize<List<Building>>(artJson, DesignDocument.JsonOptions)!.Single(b => b.Name == "Mine").Art!;
Check(artDesign.Validate() is null && artBack.Layers[0].Motions[0].Amount == 360 && artBack.Layers[0].Shapes.Count == 1,
    "Building art must validate and round trip.");
Check(!BareDesign().Files().Single(f => f.Name == "buildings.json").Json.Contains("\"Art\""), "Buildings without art must not gain a field.");
art.Layers[0].Motions[0] = art.Layers[0].Motions[0] with { Period = 0 };
Check(artDesign.Validate() is not null, "A motion with no period must be rejected.");
foreach (var badArt in new[] { "nonsense", """{"layers":[]}""", artReply.Replace("spin", "teleport"), artReply.Replace("#FF0000", "red") })
    try
    {
        BuildingArtGenerator.ToArt(badArt, 2, 2);
        throw new Exception($"Unusable building art must be rejected: {badArt}");
    }
    catch (InvalidDataException) { }

var badResources = BareDesign();
badResources.Resources[0].Material = "Mystery";
Check(badResources.Validate() is not null, "Resources must use a known material.");
badResources.Resources[0].Material = "Iron Ore";
Check(badResources.Validate() is not null, "A material can only be one resource.");
badResources.Resources[0].Material = "Coal";
badResources.Resources[0].Terrains = "Unknown";
Check(badResources.Validate() is not null, "Resources must spawn on known terrains.");
badResources.Resources[0].Terrains = "Sand";
badResources.Resources[0].Color = "black";
Check(badResources.Validate() is not null, "Malformed resource colours must be rejected.");
badResources.Resources[0].Color = "#000000";
badResources.Terrains[0].Amount = 101;
Check(badResources.Validate() is not null, "Terrain amounts above 100 must be rejected.");
badResources.Terrains[0].Amount = 100;
badResources.WorldGeneration.RouteWidth = 9;
Check(badResources.Validate() is not null, "Route widths above 5 must be rejected.");

Exception? renderError = null;
var renderThread = new Thread(() =>
{
    try
    {
        var surface = new TileSurface(generated, palette);
        surface.Update(600);
        var ruledSurface = new TileSurface(ruledWorld, ruledPalette);
        ruledSurface.Update(600);
        var window = new MainWindow();
        var preview = new TerrainPreview();
        var borderBox = (System.Windows.Controls.CheckBox)preview.FindName("ZoneBordersBox");
        Check(borderBox.IsChecked == false, "Zone borders should not obscure the map by default.");
        var borderMethod = typeof(TerrainPreview).GetMethod("ZoneBoundaries", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var border = (System.Windows.Media.Imaging.BitmapSource)borderMethod.Invoke(null, [2, 1, new[] { 0, 1 }, 16])!;
        var borderPixels = new byte[border.PixelWidth * border.PixelHeight * 4];
        border.CopyPixels(borderPixels, border.PixelWidth * 4, 0);
        Check(Enumerable.Range(0, border.PixelWidth * border.PixelHeight).Count(i => borderPixels[i * 4 + 3] != 0) == 16,
            "Zone borders should draw thin lines rather than shading whole tiles.");
        var document = (DesignDocument)window.DataContext;
        var subject = document.Terrains[0];
        subject.OnlyOn = "missing";
        var button = new System.Windows.Controls.Button { DataContext = subject, Tag = "OnlyOn" };
        var handler = typeof(MainWindow).GetMethod("TerrainRules_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        void Open() => handler.Invoke(window, [button, new System.Windows.RoutedEventArgs()]);
        Open();
        var menu = button.ContextMenu;
        var missing = menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "missing");
        Check(missing.IsChecked, "An existing missing reference must remain available for removal.");
        var waterItem = menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "Water");
        waterItem.IsChecked = true;
        waterItem.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Check(subject.OnlyOn == "missing, Water", "Selecting a terrain must preserve existing selections.");
        missing.IsChecked = false;
        missing.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Check(subject.OnlyOn == "Water", "Deselecting a terrain must remove it from the rule.");
        menu.IsOpen = false;
        document.Terrains.Add(new Terrain { Name = "Lava" });
        button.Tag = "NotNextTo";
        Open();
        var lavaItem = button.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "Lava");
        lavaItem.IsChecked = true;
        lavaItem.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Check(subject.NotNextTo == "Lava" && subject.OnlyOn == "Water", "Both selectors must update their own rules.");
        button.ContextMenu.IsOpen = false;
        var zone = new Zone { Name = "Test", Terrains = "missing" };
        var zoneButton = new System.Windows.Controls.Button { DataContext = zone };
        var zoneHandler = typeof(MainWindow).GetMethod("ZoneTerrains_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        zoneHandler.Invoke(window, [zoneButton, new System.Windows.RoutedEventArgs()]);
        var zoneWater = zoneButton.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "Water");
        zoneWater.IsChecked = true;
        zoneWater.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Check(zone.Terrains == "missing, Water", "Zone terrain selector must preserve existing selections.");
        zoneButton.ContextMenu.IsOpen = false;

        var previousContext = SynchronizationContext.Current;
        try
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            var previewDesign = BareDesign();
            preview.DataContext = previewDesign;
            var smoothnessSlider = (System.Windows.Controls.Slider)preview.FindName("ZoneSmoothnessSlider");
            var bindingFrame = new System.Windows.Threading.DispatcherFrame();
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(() => bindingFrame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(bindingFrame);
            smoothnessSlider.SetCurrentValue(System.Windows.Controls.Slider.ValueProperty, 75.0);
            Check(previewDesign.WorldGeneration.ZoneSmoothness == 75, "The zone smoothness slider must update the design.");
            previewDesign.WorldGeneration.ZoneSmoothness = 30;
            Check(smoothnessSlider.Value == 30, "The zone smoothness slider must reflect loaded settings.");
            typeof(TerrainPreview).GetMethod("Refresh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(preview, null);
            var frame = new System.Windows.Threading.DispatcherFrame();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            poll.Tick += (_, _) =>
            {
                if (((System.Windows.Controls.TextBlock)preview.FindName("StatsText")).Text.Length == 0 &&
                    elapsed.Elapsed < TimeSpan.FromSeconds(15)) return;
                poll.Stop();
                frame.Continue = false;
            };
            poll.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Check(((System.Windows.Controls.Image)preview.FindName("MapImage")).Source is not null &&
                !((System.Windows.Controls.Button)preview.FindName("CancelSearchButton")).IsEnabled,
                "The asynchronous preview should publish its completed map and finish the search.");

            preview.Measure(new System.Windows.Size(1200, 800));
            preview.Arrange(new System.Windows.Rect(0, 0, 1200, 800));
            preview.UpdateLayout();
            void Press(string handlerName) => typeof(TerrainPreview)
                .GetMethod(handlerName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(preview, [preview, new System.Windows.RoutedEventArgs()]);
            var scale = (System.Windows.Media.ScaleTransform)preview.FindName("MapScale");
            var scroll = (System.Windows.Controls.ScrollViewer)preview.FindName("MapScroll");
            Press("ZoomFit_Click");
            preview.UpdateLayout();
            Check(scroll.ScrollableWidth < 1 && scroll.ScrollableHeight < 1, "Fit should show the whole map.");
            Press("ZoomActual_Click");
            Check(scale.ScaleX == 1 && scroll.ScrollableWidth > 0, "100% should show a scrollable map.");
            Press("ZoomIn_Click");
            Check(scale.ScaleX == 1.25, "Zoom in should enlarge the map.");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
    }
    catch (Exception ex) { renderError = ex; }
});
renderThread.SetApartmentState(ApartmentState.STA);
renderThread.Start();
renderThread.Join();
if (renderError is not null) throw new Exception("Rendering added terrain failed.", renderError);

var seed = DesignDocument.Load(Path.GetFullPath(args[0]));
Check(seed.Validate() is null, "The supplied design files should be valid.");
var initialFiles = DesignDocument.CreateInitial().Files().ToDictionary(f => f.Name, f => f.Json);
// Generated icons and art are added to a design over time, so they are not part of the starting data.
var startingData = DesignDocument.Load(Path.GetFullPath(args[0]));
foreach (var material in startingData.Materials) material.Icon = "";
foreach (var building in startingData.Buildings) building.Art = null;
foreach (var file in startingData.Files())
    Check(file.Json == initialFiles[file.Name],
          $"New designs and the supplied design files should have the same starting data ({file.Name} differs).");
Check(seed.Buildings.Single(x => x.Name == "Smelter").Width == 2, "Smelter dimensions were not loaded.");
Check(seed.Processes.Single(x => x.Name == "Iron ingots").Seconds is null, "Undecided durations should remain null.");
Check(seed.Monsters.Count == 0, "No monster types should be invented.");

var folder = Path.Combine(Path.GetTempPath(), "vibegame-design-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    seed.Monsters.Add(new Monster { Name = "Flyer", Movement = "Flying", Health = 10, Speed = 2 });
    foreach (var file in seed.Files()) File.WriteAllText(Path.Combine(folder, file.Name), file.Json);
    var roundTrip = DesignDocument.Load(folder);
    Check(roundTrip.Validate() is null && roundTrip.Monsters.Single().Movement == "Flying", "Round trip failed.");
    roundTrip.WorldGeneration.ZoneSmoothness = 80;
    foreach (var file in roundTrip.Files()) File.WriteAllText(Path.Combine(folder, file.Name), file.Json);
    Check(DesignDocument.Load(folder).WorldGeneration.ZoneSmoothness == 80, "Zone smoothness must round trip.");
    roundTrip.WorldGeneration.ZoneSmoothness = 101;
    Check(roundTrip.Validate() is not null, "Out-of-range zone smoothness must be rejected.");
    roundTrip.WorldGeneration.ZoneSmoothness = 50;
    File.WriteAllText(Path.Combine(folder, "world-generation.json"), "[]");
    try
    {
        DesignDocument.Load(folder);
        throw new Exception("A world-generation file without its settings object must be rejected.");
    }
    catch (InvalidDataException) { }
    File.Delete(Path.Combine(folder, "world-generation.json"));
    Check(DesignDocument.Load(folder).WorldGeneration.ZoneSmoothness == 50, "Older folders must use the default zone smoothness.");
    Check(roundTrip.Terrains.Select(t => t.ToSpec()).SequenceEqual(seed.Terrains.Select(t => t.ToSpec())), "Terrain art settings did not round trip.");
    roundTrip.Zones.Clear();
    roundTrip.Zones.Add(new Zone { Name = "Meadow", Terrains = "Solid ground, Water", MinPercent = 20, MinCount = 2 });
    foreach (var file in roundTrip.Files()) File.WriteAllText(Path.Combine(folder, file.Name), file.Json);
    var loadedZone = DesignDocument.Load(folder).Zones.Single();
    Check(loadedZone.Name == "Meadow" && loadedZone.Terrains == "Solid ground, Water" &&
        loadedZone.MinPercent == 20 && loadedZone.MinCount == 2, "Zone settings must round trip.");
    File.Delete(Path.Combine(folder, "zones.json"));
    Check(DesignDocument.Load(folder).Zones.Count == 0, "Older folders without zones must remain loadable.");
    Check(DesignDocument.Load(folder).Resources.Count == 2, "Resources must round trip.");
    File.Delete(Path.Combine(folder, "resources.json"));
    Check(DesignDocument.Load(folder).Resources.Count == 0, "Older folders without resources must remain loadable.");
    roundTrip.Zones.Clear();
    roundTrip.Terrains[0].NotNextTo = "Water";
    foreach (var file in roundTrip.Files()) File.WriteAllText(Path.Combine(folder, file.Name), file.Json);
    Check(DesignDocument.Load(folder).Terrains[0].NotNextTo == "Water", "Terrain rules must round trip.");
    roundTrip.Terrains[0].NotNextTo = "";
    roundTrip.Terrains[0].BaseColor = "green";
    Check(roundTrip.Validate() is not null, "Malformed terrain colours must be rejected.");
    roundTrip.Terrains[0].BaseColor = "#588A3C";
    roundTrip.Terrains[0].Generator = "Lava";
    Check(roundTrip.Validate() is not null, "Unknown tile generators must be rejected.");
    roundTrip.Terrains[0].Generator = "Speckle";
    roundTrip.Terrains[0].Detail = 101;
    Check(roundTrip.Validate() is not null, "Terrain detail outside 0-100 must be rejected.");
    roundTrip.Terrains[0].Detail = 100;
    Check(roundTrip.Validate() is null, "Restored terrain settings should be valid.");
    roundTrip.Terrains[0].MinHubDistance = -1;
    Check(roundTrip.Validate() is not null, "Negative hub distances must be rejected.");
    roundTrip.Terrains[0].MinHubDistance = 0;

    // Terrain with a minimum hub distance must never be generated closer than that.
    int[] limits = [12, 12, 0, 0, 25];
    foreach (var name in new[] { "ironhold", "dunes", "seed-3", "seed-4" })
    {
        var world = TerrainWorld.Generate(new TerrainOptions(name, 96, 60, 0.3, 0.2, 0.2, 22, limits));
        Check(world.Hub is not null, "Generated worlds should have a hub.");
        for (int kind = 0; kind < 5; kind++)
            Check(limits[kind] == 0 || (world.NearestToHub(kind) ?? double.PositiveInfinity) >= limits[kind],
                  $"Seed '{name}': {TerrainKind.Names[kind]} is closer than {limits[kind]} tiles to the hub.");
    }
    Check(TerrainWorld.Generate(new TerrainOptions("dunes", 96, 60, 0.3, 0.2, 0.2, 22, limits)).T
          .SequenceEqual(TerrainWorld.Generate(new TerrainOptions("dunes", 96, 60, 0.3, 0.2, 0.2, 22, limits)).T),
          "Generation should be reproducible from the seed.");
    roundTrip.Processes[0].Inputs = "Coal:0";
    Check(roundTrip.Validate() is not null, "Zero ingredient quantities must be rejected.");
    roundTrip.Processes[0].Inputs = "Coal:1; Coal:2";
    Check(roundTrip.Validate() is not null, "Duplicate ingredients must be rejected.");
    roundTrip.Processes[0].Inputs = "Coal:1";
    roundTrip.Processes[0].Inputs = "Mystery:1";
    Check(roundTrip.Validate() is not null, "Materials missing from the Materials tab must be rejected.");
    roundTrip.Processes[0].Inputs = "Coal:1";
    File.Delete(Path.Combine(folder, "materials.json"));
    Check(DesignDocument.Load(folder).Materials.Count == 5, "Folders without materials.json should derive materials from recipes.");
    roundTrip.Processes[0].Building = "Missing";
    Check(roundTrip.Validate() is not null, "Missing buildings must be rejected.");
    roundTrip.Processes[0].Building = "Smelter";
    roundTrip.Monsters[0].Movement = "Swimming";
    Check(roundTrip.Validate() is not null, "Unknown movement types must be rejected.");
    File.WriteAllText(Path.Combine(folder, "monsters.json"), """[{"Name":"Flyer","Unknown":1}]""");
    try
    {
        DesignDocument.Load(folder);
        throw new Exception("Unknown fields must not be silently lost.");
    }
    catch (JsonException) { }
    Console.WriteLine("Design data checks passed.");
}
finally
{
    Directory.Delete(folder, true);
}
