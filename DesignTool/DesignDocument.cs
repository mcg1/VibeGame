using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace VibeGame.DesignTool;

public sealed class Terrain : INotifyPropertyChanged
{
    private string generator = TileGenerators.Speckle;
    private string baseColor = "#808080", darkColor = "#606060", lightColor = "#A0A0A0", accentColor = "#404040";
    private int detail = 50;
    private bool? isFlat;
    private string onlyOn = "", notNextTo = "";
    private TileSurface? surface;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = "";
    public bool GroundPassable { get; set; }
    public bool Buildable { get; set; }
    public bool IsFlat
    {
        get => isFlat ?? TileGenerators.DefaultIsFlat(generator);
        set { if (isFlat != value) { isFlat = value; PropertyChanged?.Invoke(this, new(nameof(IsFlat))); } }
    }
    public string AllowedBuildings { get; set; } = "";

    // How the tile art is drawn in code. See TileGenerators for what each generator uses the colours for.
    public string Generator { get => generator; set => SetArt(ref generator, value); }
    public string BaseColor { get => baseColor; set => SetArt(ref baseColor, value); }
    public string DarkColor { get => darkColor; set => SetArt(ref darkColor, value); }
    public string LightColor { get => lightColor; set => SetArt(ref lightColor, value); }
    public string AccentColor { get => accentColor; set => SetArt(ref accentColor, value); }
    public int Detail { get => detail; set => SetArt(ref detail, value); }

    // Generated terrain of this type stays at least this many tiles from the hub (0 = no limit).
    public int MinHubDistance { get; set; }
    public string OnlyOn
    {
        get => onlyOn;
        set { if (onlyOn != value) { onlyOn = value; PropertyChanged?.Invoke(this, new(nameof(OnlyOn))); } }
    }
    public string NotNextTo
    {
        get => notNextTo;
        set { if (notNextTo != value) { notNextTo = value; PropertyChanged?.Invoke(this, new(nameof(NotNextTo))); } }
    }

    // Share of the map (percent) in zones that allow this terrain. Speckle (ground) terrains fill what is left,
    // split in proportion to their amounts.
    private int? amount;
    private int patchSize = 22;
    public int Amount
    {
        get => amount ?? TileGenerators.DefaultAmount(generator);
        set { if (amount != value) { amount = value; PropertyChanged?.Invoke(this, new(nameof(Amount))); } }
    }
    // Typical width in tiles of one patch of this terrain.
    public int PatchSize
    {
        get => patchSize;
        set { if (patchSize != value) { patchSize = value; PropertyChanged?.Invoke(this, new(nameof(PatchSize))); } }
    }

    // A short row of tile variants for the editor; not part of the saved data.
    [JsonIgnore]
    public ImageSource Sample => (surface ??= BuildSample()).Bitmap;

    public Terrain() { }

    public static Terrain FromPreset(TerrainPreset preset) => new()
    {
        Name = preset.Name, Generator = preset.Generator, BaseColor = preset.Base, DarkColor = preset.Dark,
        LightColor = preset.Light, AccentColor = preset.Accent, Detail = preset.Detail,
        IsFlat = TileGenerators.DefaultIsFlat(preset.Generator),
    };

    public TerrainSpec ToSpec() => new(generator, Color(baseColor), Color(darkColor), Color(lightColor), Color(accentColor), Math.Clamp(detail, 0, 100));

    private static Rgb Color(string? hex) => Rgb.TryParse(hex, out var c) ? c : new Rgb(128, 128, 128);

    public void ShiftColors(double degrees)
    {
        string Shift(string hex) => Color(hex).ShiftHue(degrees).ToHex();
        BaseColor = Shift(baseColor); DarkColor = Shift(darkColor); LightColor = Shift(lightColor); AccentColor = Shift(accentColor);
    }

    public void UpdateSample(double ms) => surface?.Update(ms);

    private TileSurface BuildSample()
    {
        var spec = ToSpec();
        int kind = TileGenerators.KindOf(spec.Generator);
        return new TileSurface(TerrainWorld.Row(kind, 1, 4), TerrainPalette.Single(kind, spec));
    }

    private void SetArt<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        surface = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (name == nameof(Generator) && isFlat is null) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFlat)));
        if (name == nameof(Generator) && amount is null) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Amount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Sample)));
    }

    public string? ArtError()
    {
        if (!TileGenerators.Names.Contains(generator)) return $"Terrain '{Name}' has an unknown generator '{generator}'.";
        if (new[] { baseColor, darkColor, lightColor, accentColor }.Any(c => !Rgb.TryParse(c, out _)))
            return $"Terrain '{Name}' colours must look like #RRGGBB.";
        return detail is < 0 or > 100 ? $"Terrain '{Name}' detail must be between 0 and 100."
            : Amount is < 0 or > 100 ? $"Terrain '{Name}' amount must be between 0 and 100."
            : PatchSize is < 8 or > 100 ? $"Terrain '{Name}' patch size must be between 8 and 100 tiles."
            : MinHubDistance is < 0 or > 500 ? $"Terrain '{Name}' minimum hub distance must be between 0 and 500 tiles." : null;
    }
}

public sealed class Building
{
    public string Name { get; set; } = "";
    public int Width { get; set; } = 1;
    public int Height { get; set; } = 1;
    public string Notes { get; set; } = "";
    public int ImageWidth { get; set; } = 256;
    public int ImageHeight { get; set; } = 256;
    public string ImagePath { get; set; } = "";

    // Layered, animated vector art. Absent until generated.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BuildingArt? Art { get; set; }
}

public sealed class Zone : INotifyPropertyChanged
{
    private string terrains = "";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name { get; set; } = "";
    public string Terrains
    {
        get => terrains;
        set { if (terrains != value) { terrains = value; PropertyChanged?.Invoke(this, new(nameof(Terrains))); } }
    }
    public int MinHubDistance { get; set; }
    public int MinPercent { get; set; }
    public int MinCount { get; set; } = 1;
}

public sealed class WorldGenerationSettings : INotifyPropertyChanged
{
    private int zoneSmoothness = 50;
    public event PropertyChangedEventHandler? PropertyChanged;
    private int routeWidth = 2;
    // Enemy routes to the hub must be at least this many tiles wide.
    public int RouteWidth
    {
        get => routeWidth;
        set { if (routeWidth != value) { routeWidth = value; PropertyChanged?.Invoke(this, new(nameof(RouteWidth))); } }
    }
    public int ZoneSmoothness
    {
        get => zoneSmoothness;
        set
        {
            if (zoneSmoothness == value) return;
            zoneSmoothness = value;
            PropertyChanged?.Invoke(this, new(nameof(ZoneSmoothness)));
        }
    }
}

public sealed class Material : INotifyPropertyChanged
{
    private string name = "", icon = "";
    private bool isRaw, imageBuilt;
    private ImageSource? image;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name
    {
        get => name;
        set { if (name != value) { name = value; PropertyChanged?.Invoke(this, new(nameof(Name))); } }
    }
    public string Notes { get; set; } = "";

    // An SVG document; see MaterialIcon. Empty until one is generated.
    public string Icon
    {
        get => icon;
        set
        {
            if (icon == value) return;
            icon = value;
            imageBuilt = false;
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
            PropertyChanged?.Invoke(this, new(nameof(IconImage)));
        }
    }

    [JsonIgnore]
    public ImageSource? IconImage
    {
        get
        {
            if (!imageBuilt) { MaterialIcon.TryParse(icon, out image, out _); imageBuilt = true; }
            return image;
        }
    }

    // True when the material has a raw resource entry. Derived by DesignDocument.RefreshRawFlags; not saved.
    [JsonIgnore]
    public bool IsRaw
    {
        get => isRaw;
        set { if (isRaw != value) { isRaw = value; PropertyChanged?.Invoke(this, new(nameof(IsRaw))); } }
    }
}

public sealed class Ingredient
{
    public string Material { get; set; } = "";
    public int Quantity { get; set; } = 1;

    public static List<Ingredient> Parse(string? value) =>
        (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(':'))
            .Select(parts => new Ingredient
            {
                Material = parts[0].Trim(),
                Quantity = parts.Length > 1 && int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var q) ? q : 1
            }).ToList();

    public static string Format(IEnumerable<Ingredient> items) =>
        string.Join("; ", items.Select(x => $"{x.Material.Trim()}:{x.Quantity.ToString(CultureInfo.InvariantCulture)}"));
}

public sealed class Process
{
    public string Name { get; set; } = "";
    public string Building { get; set; } = "";
    public string Inputs { get; set; } = "";
    public string Outputs { get; set; } = "";
    public double? Seconds { get; set; }
}

public sealed class Monster
{
    public string Name { get; set; } = "";
    public string Movement { get; set; } = "Ground";
    public double? Health { get; set; }
    public double? Speed { get; set; }
    public string Notes { get; set; } = "";
    public int ImageWidth { get; set; } = 256;
    public int ImageHeight { get; set; } = 256;
    public string ImagePath { get; set; } = "";
}

public sealed class DesignDocument
{
    public ObservableCollection<Terrain> Terrains { get; set; } = [];
    public ObservableCollection<Zone> Zones { get; set; } = [];
    public ObservableCollection<Resource> Resources { get; set; } = [];
    public WorldGenerationSettings WorldGeneration { get; set; } = new();
    public ObservableCollection<Building> Buildings { get; set; } = [];
    public ObservableCollection<Material> Materials { get; set; } = [];
    public ObservableCollection<Process> Processes { get; set; } = [];
    public ObservableCollection<Monster> Monsters { get; set; } = [];

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keeps the SVG in materials.json readable instead of < escapes.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static Terrain Preset(string preset, string name, Action<Terrain> rules)
    {
        var terrain = Terrain.FromPreset(TerrainPresets.Get(preset));
        terrain.Name = name;
        rules(terrain);
        return terrain;
    }

    public static DesignDocument CreateInitial() => new()
    {
        Terrains =
        [
            Preset("Grassland", "Solid ground", t => { t.GroundPassable = true; t.Buildable = true; }),
            Preset("Sand", "Sand", t => t.GroundPassable = true),
            Preset("Rock", "Mountains / rocks", _ => { }),
            Preset("Water", "Water", t => t.AllowedBuildings = "Water pump"),
            Preset("Lava", "Lava", _ => { }),
            Preset("Red sand", "Red sand", t => t.GroundPassable = true)
        ],
        Zones =
        [
            new() { Name = "Basic", Terrains = "Solid ground, Sand, Mountains / rocks, Water" },
            new() { Name = "Lava", Terrains = "Lava, Red sand, Mountains / rocks", MinHubDistance = 40, MinPercent = 10 }
        ],
        WorldGeneration = new(),
        Resources =
        [
            new() { Material = "Coal", Color = "#1E1E22", Terrains = "Solid ground, Sand", SiteSize = 40, Frequency = 3, StartingSite = true },
            new() { Material = "Iron Ore", Color = "#A8552F", Terrains = "Solid ground, Sand", SiteSize = 40, Frequency = 3, StartingSite = true }
        ],
        Buildings =
        [
            new() { Name = "Hub", Width = 6, Height = 6 },
            new() { Name = "Storage container", Width = 3, Height = 3 },
            new() { Name = "Building supply warehouse", Width = 3, Height = 3 },
            new() { Name = "Forge", Width = 4, Height = 3 },
            new() { Name = "Basic factory", Width = 4, Height = 4 },
            new() { Name = "Mine", Width = 2, Height = 2 },
            new() { Name = "Smelter", Width = 2, Height = 2, Notes = "Input: 10 coal and 10 iron ore; output: 10 units." },
            new() { Name = "Conveyor", Notes = "Initial throughput: 10 items per second." }
        ],
        Materials =
        [
            new() { Name = "Coal" },
            new() { Name = "Iron Ore" },
            new() { Name = "Iron ingot" },
            new() { Name = "Gear" },
            new() { Name = "Iron bar" }
        ],
        Processes =
        [
            new() { Name = "Iron ingots", Building = "Smelter", Inputs = "Coal:1; Iron Ore:2", Outputs = "Iron ingot:2" },
            new() { Name = "Gear", Building = "Forge", Inputs = "Iron ingot:1", Outputs = "Gear:1" },
            new() { Name = "Iron bar", Building = "Forge", Inputs = "Iron ingot:2", Outputs = "Iron bar:1" }
        ]
    };

    private static ObservableCollection<T> ReadList<T>(string path) =>
        JsonSerializer.Deserialize<ObservableCollection<T>>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"{Path.GetFileName(path)} must contain a JSON array.");

    public static DesignDocument Load(string folder)
    {
        var document = new DesignDocument
        {
            Terrains = ReadList<Terrain>(Path.Combine(folder, "terrain.json")),
            Buildings = ReadList<Building>(Path.Combine(folder, "buildings.json")),
            Processes = ReadList<Process>(Path.Combine(folder, "processes.json")),
            Monsters = ReadList<Monster>(Path.Combine(folder, "monsters.json"))
        };
        var materialsPath = Path.Combine(folder, "materials.json");
        var zonesPath = Path.Combine(folder, "zones.json");
        if (File.Exists(zonesPath)) document.Zones = ReadList<Zone>(zonesPath);
        var resourcesPath = Path.Combine(folder, "resources.json");
        if (File.Exists(resourcesPath)) document.Resources = ReadList<Resource>(resourcesPath);
        var generationPath = Path.Combine(folder, "world-generation.json");
        if (File.Exists(generationPath))
        {
            var settings = ReadList<WorldGenerationSettings>(generationPath);
            if (settings.Count != 1 || settings[0] is null)
                throw new InvalidDataException("world-generation.json must contain exactly one settings object.");
            document.WorldGeneration = settings[0];
        }
        if (File.Exists(materialsPath)) document.Materials = ReadList<Material>(materialsPath);
        else
            // Folders saved before materials.json existed: seed the list from the recipes.
            foreach (var process in document.Processes.Where(x => x is not null))
                foreach (var ingredient in Ingredient.Parse(process.Inputs).Concat(Ingredient.Parse(process.Outputs)))
                    if (ingredient.Material.Length > 0 &&
                        !document.Materials.Any(x => string.Equals(x.Name, ingredient.Material, StringComparison.OrdinalIgnoreCase)))
                        document.Materials.Add(new Material { Name = ingredient.Material });
        return document;
    }

    public IEnumerable<(string Name, string Json)> Files()
    {
        yield return ("terrain.json", JsonSerializer.Serialize(Terrains, JsonOptions));
        yield return ("zones.json", JsonSerializer.Serialize(Zones, JsonOptions));
        yield return ("resources.json", JsonSerializer.Serialize(Resources, JsonOptions));
        yield return ("world-generation.json", JsonSerializer.Serialize(new[] { WorldGeneration }, JsonOptions));
        yield return ("buildings.json", JsonSerializer.Serialize(Buildings, JsonOptions));
        yield return ("materials.json", JsonSerializer.Serialize(Materials, JsonOptions));
        yield return ("processes.json", JsonSerializer.Serialize(Processes, JsonOptions));
        yield return ("monsters.json", JsonSerializer.Serialize(Monsters, JsonOptions));
    }

    private static bool ValidNames(IEnumerable<string?> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name.Trim())) return false;
        return true;
    }

    public string? ValidateTerrainRules()
    {
        if (!ValidNames(Terrains.Select(t => t.Name)))
            return "Terrain names must be nonempty and unique.";
        var names = Terrains.ToDictionary(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        foreach (var terrain in Terrains)
        {
            if (terrain.OnlyOn is null || terrain.NotNextTo is null)
                return $"Terrain '{terrain.Name}' has a null rule.";
            foreach (var name in RuleNames(terrain.OnlyOn).Concat(RuleNames(terrain.NotNextTo)))
                if (!names.ContainsKey(name))
                    return $"Terrain '{terrain.Name}' refers to unknown terrain '{name}'.";
        }
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Cyclic(string name)
        {
            if (visiting.Contains(name)) return true;
            if (!visited.Add(name)) return false;
            visiting.Add(name);
            foreach (var parent in RuleNames(names[name].OnlyOn))
                if (Cyclic(parent)) return true;
            visiting.Remove(name);
            return false;
        }
        return names.Keys.Any(Cyclic) ? "Terrain 'only on' rules contain a cycle." : null;
    }

    private static bool SameName(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public Resource? RawResource(string material) => Resources.FirstOrDefault(r => SameName(r.Material, material));

    public void RefreshRawFlags()
    {
        foreach (var material in Materials) material.IsRaw = RawResource(material.Name) is not null;
    }

    // Adds or removes the map deposit settings that make a material a raw resource.
    public void SetRaw(Material material, bool raw)
    {
        var existing = RawResource(material.Name);
        if (raw && existing is null)
            Resources.Add(new Resource
            {
                Material = material.Name.Trim(),
                // A starting point that validates; tune it on the Raw resources tab.
                Terrains = Terrains.FirstOrDefault(t => t.Buildable)?.Name ?? Terrains.FirstOrDefault()?.Name ?? "",
            });
        else if (!raw && existing is not null) Resources.Remove(existing);
        material.IsRaw = raw;
    }

    // Carries a material's new name into its raw resource and recipes. Returns false, changing nothing,
    // when the new name is blank or belongs to another material.
    public bool RenameMaterial(Material material, string oldName)
    {
        var name = material.Name.Trim();
        if (string.IsNullOrWhiteSpace(oldName)) return true;
        if (name.Length == 0 || Materials.Any(m => m != material && SameName(m.Name, name))) return false;
        foreach (var resource in Resources.Where(r => SameName(r.Material, oldName)).ToList()) resource.Material = name;
        string Renamed(string list)
        {
            var items = Ingredient.Parse(list);
            var matches = items.Where(x => SameName(x.Material, oldName)).ToList();
            if (matches.Count == 0) return list;
            foreach (var item in matches) item.Material = name;
            return Ingredient.Format(items);
        }
        foreach (var process in Processes)
        {
            process.Inputs = Renamed(process.Inputs);
            process.Outputs = Renamed(process.Outputs);
        }
        return true;
    }

    public string? ValidateResources()
    {
        if (Resources is null || Resources.Any(r => r is null)) return "Resources must be an array of objects.";
        if (!ValidNames(Resources.Select(r => r.Material))) return "Each resource needs its own material.";
        if (Resources.Count > 200) return "No more than 200 resources are supported.";
        var materials = Materials.Select(m => m.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var terrains = Terrains.Select(t => t.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in Resources)
        {
            var name = resource.Material.Trim();
            if (!materials.Contains(name)) return $"Raw resource '{name}' is not on the Materials tab.";
            if (!Rgb.TryParse(resource.Color, out _)) return $"Resource '{name}' colour must look like #RRGGBB.";
            if (resource.Terrains is null || RuleNames(resource.Terrains).Length == 0)
                return $"Resource '{name}' must spawn on at least one terrain.";
            foreach (var terrain in RuleNames(resource.Terrains))
                if (!terrains.Contains(terrain)) return $"Resource '{name}' refers to unknown terrain '{terrain}'.";
            if (resource.SiteSize is < 1 or > 500 || resource.Frequency is < 0 or > 50 || resource.MinHubDistance is < 0 or > 500)
                return $"Resource '{name}' needs a site size of 1-500, 0-50 sites per 100 x 100 and a hub distance of 0-500.";
        }
        return null;
    }

    public static string[] RuleNames(string value) => ParsedRules.GetOrAdd(value,
        text => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    // Map generation asks for the same few lists millions of times. Callers must not change the returned array.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> ParsedRules = new();

    public string? ValidateWorldGeneration() =>
        WorldGeneration is not null && WorldGeneration.RouteWidth is < 1 or > 5 ? "Route width must be between 1 and 5 tiles." :
        WorldGeneration is null || WorldGeneration.ZoneSmoothness is < 0 or > 100
            ? "Zone smoothness must be between 0 and 100." : null;

    public string? ValidateZones()
    {
        if (Zones is null || Zones.Any(z => z is null)) return "Zones must be an array of objects.";
        if (!ValidNames(Zones.Select(z => z.Name))) return "Zone names must be nonempty and unique.";
        var terrains = Terrains.Select(t => t.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var zone in Zones)
        {
            if (zone.Terrains is null || RuleNames(zone.Terrains).Length == 0)
                return $"Zone '{zone.Name}' must allow at least one terrain.";
            foreach (var name in RuleNames(zone.Terrains))
                if (!terrains.Contains(name)) return $"Zone '{zone.Name}' refers to unknown terrain '{name}'.";
            if (zone.MinHubDistance is < 0 or > 500 || zone.MinPercent is < 0 or > 100 || zone.MinCount is < 1 or > 20)
                return $"Zone '{zone.Name}' needs a hub distance of 0-500, a percentage of 0-100 and a count of 1-20.";
        }
        if (Zones.Sum(z => (long)z.MinPercent) > 100) return "Zone minimum percentages cannot total more than 100%.";
        return null;
    }

    internal static bool ValidMaterials(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.Split(';'))
        {
            var parts = entry.Split(':');
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || !names.Add(parts[0].Trim()) ||
                !int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0)
                return false;
        }
        return true;
    }

    public string? Validate()
    {
        if (Terrains is null || Zones is null || Buildings is null || Materials is null || Processes is null || Monsters is null ||
            Terrains.Any(x => x is null) || Buildings.Any(x => x is null) || Materials.Any(x => x is null) ||
            Processes.Any(x => x is null) || Monsters.Any(x => x is null))
            return "Each file must contain an array of objects.";
        if (!ValidNames(Terrains.Select(x => x.Name)) || !ValidNames(Buildings.Select(x => x.Name)) ||
            !ValidNames(Materials.Select(x => x.Name)) || Materials.Any(x => x.Notes is null) ||
            !ValidNames(Processes.Select(x => x.Name)) || !ValidNames(Monsters.Select(x => x.Name)))
            return "Names must be nonempty and unique within each tab.";
        foreach (var material in Materials)
        {
            if (material.Icon is null) return $"Material '{material.Name}' has a null icon.";
            if (material.Icon.Length > 0 && !MaterialIcon.TryParse(material.Icon, out _, out var iconError))
                return $"Material '{material.Name}': {iconError}";
        }
        if (Terrains.Any(x => x.AllowedBuildings is null || x.Generator is null || x.BaseColor is null || x.DarkColor is null ||
                x.LightColor is null || x.AccentColor is null) ||
            Buildings.Any(x => x.Width <= 0 || x.Height <= 0 || x.ImageWidth <= 0 || x.ImageHeight <= 0 || x.Notes is null || x.ImagePath is null) ||
            Monsters.Any(x => x.ImageWidth <= 0 || x.ImageHeight <= 0 || x.Notes is null || x.ImagePath is null))
            return "Dimensions must be positive, and text fields cannot be null.";
        foreach (var building in Buildings.Where(x => x.Art is not null))
            if (!BuildingArtView.TryCreate(building.Art, out _, out var buildingError))
                return $"Building '{building.Name}': {buildingError}";
        var artError = Terrains.Select(x => x.ArtError()).FirstOrDefault(x => x is not null);
        if (artError is not null) return artError;
        var ruleError = ValidateTerrainRules();
        if (ruleError is not null) return ruleError;
        var resourceError = ValidateResources();
        if (resourceError is not null) return resourceError;
        var zoneError = ValidateZones();
        if (zoneError is not null) return zoneError;
        var generationError = ValidateWorldGeneration();
        if (generationError is not null) return generationError;
        if (Monsters.Any(x => (x.Movement != "Ground" && x.Movement != "Flying") ||
            (x.Health.HasValue && (!double.IsFinite(x.Health.Value) || x.Health.Value <= 0)) ||
            (x.Speed.HasValue && (!double.IsFinite(x.Speed.Value) || x.Speed.Value <= 0))))
            return "Monster movement must be Ground or Flying; health and speed must be positive when specified.";
        var buildings = Buildings.Select(x => x.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var materials = Materials.Select(x => x.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Processes)
        {
            if (string.IsNullOrWhiteSpace(process.Building) || !buildings.Contains(process.Building.Trim()))
                return $"Process '{process.Name}' must refer to an existing building.";
            if (!ValidMaterials(process.Inputs) || !ValidMaterials(process.Outputs))
                return $"Process '{process.Name}' needs inputs and outputs in Material:quantity format, separated by semicolons.";
            var unknown = Ingredient.Parse(process.Inputs).Concat(Ingredient.Parse(process.Outputs))
                .FirstOrDefault(x => !materials.Contains(x.Material));
            if (unknown is not null)
                return $"Process '{process.Name}' uses '{unknown.Material}', which is not on the Materials tab.";
            if (process.Seconds.HasValue && (!double.IsFinite(process.Seconds.Value) || process.Seconds.Value <= 0))
                return $"Process '{process.Name}' must have positive seconds, or leave them blank.";
        }
        return null;
    }
}
