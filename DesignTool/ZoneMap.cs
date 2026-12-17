namespace VibeGame.DesignTool;

public static class ZoneMap
{
    public static bool Allows(Zone zone, string name) =>
        DesignDocument.RuleNames(zone.Terrains).Contains(name, StringComparer.OrdinalIgnoreCase);

    public static bool AllowsAt(IReadOnlyList<Zone> zones, int[] map, int width, int cell, TerrainPalette.Variant terrain)
    {
        int zone = map[cell];
        if (terrain.IsFallback || !Allows(zones[zone], terrain.Name)) return false;
        if (terrain.IsFlat) return true;
        bool AllowedNeighbor(int neighbor) => map[neighbor] == zone || Allows(zones[map[neighbor]], terrain.Name);
        int x = cell % width;
        return (x == 0 || AllowedNeighbor(cell - 1)) &&
            (x + 1 == width || AllowedNeighbor(cell + 1)) &&
            (cell < width || AllowedNeighbor(cell - width)) &&
            (cell + width >= map.Length || AllowedNeighbor(cell + width));
    }

    public static int[] RegionCounts(int[] map, int w, int h, int zoneCount)
    {
        var counts = new int[zoneCount];
        foreach (var blob in ZoneSearch.Components(map, w, h)) counts[map[blob[0]]]++;
        return counts;
    }
}
