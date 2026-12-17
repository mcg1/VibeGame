using System.ComponentModel;

namespace VibeGame.DesignTool;

/// <summary>A deposit of a material: what it looks like on the map, where it spawns and how big its sites are.</summary>
public sealed class Resource : INotifyPropertyChanged
{
    private string terrains = "", color = "#808080";
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Material { get; set; } = "";
    public string Color
    {
        get => color;
        set { if (color != value) { color = value; PropertyChanged?.Invoke(this, new(nameof(Color))); } }
    }
    public string Terrains
    {
        get => terrains;
        set { if (terrains != value) { terrains = value; PropertyChanged?.Invoke(this, new(nameof(Terrains))); } }
    }
    // Approximate number of tiles in one site.
    public int SiteSize { get; set; } = 30;
    // Sites per 10,000 map tiles (a 100 x 100 area).
    public int Frequency { get; set; } = 3;
    public int MinHubDistance { get; set; }
    // Guarantees one extra site close to the hub, ignoring MinHubDistance.
    public bool StartingSite { get; set; }

    public Resource Copy() => (Resource)MemberwiseClone();
}
