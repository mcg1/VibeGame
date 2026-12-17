using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VibeGame.DesignTool;

public partial class MainWindow : Window
{
    private DesignDocument document = DesignDocument.CreateInitial();
    private string? filePath;
    private string savedSnapshot = "";

    public MainWindow()
    {
        InitializeComponent();
        MovementColumn.ItemsSource = new[] { "Ground", "Flying" };
        GeneratorColumn.ItemsSource = TileGenerators.Names;
        PresetBox.ItemsSource = TerrainPresets.All;
        PresetBox.SelectedIndex = 0;
        DataContext = document;
        BindChoices();
        savedSnapshot = Serialize();

        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            if (ReferenceEquals(Tabs.SelectedItem, BuildingsTab))
                artView?.Update(clock.Elapsed.TotalSeconds, WorkingBox.IsChecked == true);
            if (!ReferenceEquals(Tabs.SelectedItem, TerrainTab)) return;
            foreach (var terrain in document.Terrains) terrain.UpdateSample(clock.ElapsedMilliseconds);
        };
        timer.Start();
    }

    private void BindChoices()
    {
        ProcessBuildingColumn.ItemsSource = document.Buildings;
        document.RefreshRawFlags();
    }

    private string Serialize() => JsonSerializer.Serialize(document, DesignDocument.JsonOptions);

    private bool CommitEdits()
    {
        foreach (var grid in new[] { TerrainGrid, ZoneGrid, ResourceGrid, BuildingGrid, MaterialGrid, ProcessGrid, MonsterGrid })
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) ||
                !grid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                MessageBox.Show(this, "Correct the highlighted cell before continuing.", "Invalid value",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }
        return true;
    }

    private bool ConfirmDiscard()
    {
        if (!CommitEdits()) return false;
        if (Serialize() == savedSnapshot) return true;
        var choice = MessageBox.Show(this, "Save changes to the current design?", "Unsaved changes",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && Save(false));
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        SetDocument(DesignDocument.CreateInitial(), null);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dialog = new OpenFolderDialog { Title = "Open design folder" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var loaded = DesignDocument.Load(dialog.FolderName);
            var error = loaded.Validate();
            if (error is not null) throw new InvalidDataException(error);
            SetDocument(loaded, dialog.FolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "Could not open design", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetDocument(DesignDocument next, string? path)
    {
        document = next;
        DataContext = document;
        BindChoices();
        filePath = path;
        FileLabel.Text = path ?? "Unsaved design";
        savedSnapshot = Serialize();
    }

    private bool Save(bool saveAs)
    {
        if (!CommitEdits()) return false;
        var error = document.Validate();
        if (error is not null)
        {
            MessageBox.Show(this, error, "Cannot save", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        var path = filePath;
        if (saveAs || path is null)
        {
            var dialog = new OpenFolderDialog { Title = "Choose design folder to save into" };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FolderName;
            if (document.Files().Any(file => File.Exists(Path.Combine(path, file.Name))) &&
                MessageBox.Show(this, "Existing design JSON files in this folder will be overwritten. Continue?",
                    "Confirm overwrite", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return false;
        }
        var written = new List<string>();
        try
        {
            var json = Serialize();
            foreach (var file in document.Files())
            {
                var target = Path.Combine(path, file.Name);
                var temporary = Path.Combine(path, $".{Guid.NewGuid():N}.tmp");
                File.WriteAllText(temporary, file.Json);
                File.Move(temporary, target, true);
                written.Add(file.Name);
            }
            filePath = path;
            FileLabel.Text = path;
            savedSnapshot = json;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var updated = written.Count == 0 ? "No files were replaced." : $"Already replaced: {string.Join(", ", written)}.";
            MessageBox.Show(this, $"{ex.Message}\n{updated}\nThe folder may contain temporary files. Save again to complete the set.",
                "Could not save design", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save(false);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => Save(true);
    private void Window_Closing(object? sender, CancelEventArgs e) => e.Cancel = !ConfirmDiscard();

    private void AddTerrain_Click(object sender, RoutedEventArgs e)
    {
        var preset = PresetBox.SelectedItem as TerrainPreset ?? TerrainPresets.All[0];
        var name = preset.Name;
        for (int n = 2; document.Terrains.Any(t => string.Equals(t.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{preset.Name} {n}";
        var terrain = Terrain.FromPreset(preset);
        terrain.Name = name;
        document.Terrains.Add(terrain);
        TerrainGrid.SelectedItem = terrain;
        TerrainGrid.ScrollIntoView(terrain);
    }

    private void RandomizeTerrain_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && TerrainGrid.SelectedItem is Terrain item) item.ShiftColors(Random.Shared.Next(40, 320));
    }

    private void TerrainRules_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Terrain terrain, Tag: string field } button || !CommitEdits()) return;
        var selected = DesignDocument.RuleNames(field == "OnlyOn" ? terrain.OnlyOn : terrain.NotNextTo).ToList();
        var names = document.Terrains.Select(t => t.Name.Trim()).Where(n => n.Length > 0)
            .Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase);
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var name in names)
        {
            var item = new MenuItem
            {
                Header = name,
                IsCheckable = true,
                StaysOpenOnClick = true,
                IsChecked = selected.Contains(name, StringComparer.OrdinalIgnoreCase)
            };
            item.Click += (_, _) =>
            {
                selected.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                if (item.IsChecked) selected.Add(name);
                var value = string.Join(", ", selected);
                if (field == "OnlyOn") terrain.OnlyOn = value;
                else terrain.NotNextTo = value;
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No named terrains", IsEnabled = false });
        button.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void ResourceTerrains_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Resource resource } button && CommitEdits())
            PickTerrains(button, resource.Terrains, value => resource.Terrains = value);
    }

    private void RawResource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: Material material } box) return;
        var raw = box.IsChecked == true;
        // Put the box back until the change is accepted.
        box.SetCurrentValue(ToggleButton.IsCheckedProperty, material.IsRaw);
        if (!CommitEdits()) return;
        if (string.IsNullOrWhiteSpace(material.Name))
            MessageBox.Show(this, "Name the material first.", "Raw resource");
        else if (raw || MessageBox.Show(this, $"Stop '{material.Name}' being a raw resource? Its spawn settings will be discarded.",
                     "Raw resource", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            document.SetRaw(material, raw);
            box.SetCurrentValue(ToggleButton.IsCheckedProperty, material.IsRaw);
        }
    }

    private string nameBeforeEdit = "";

    private void MaterialGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is Material material) nameBeforeEdit = material.Name;
    }

    // The name binding has already updated the material, so carry the change into everything that refers to it.
    private void MaterialGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.Column != MaterialNameColumn || e.Row.Item is not Material material || material.Name == nameBeforeEdit) return;
        if (document.RenameMaterial(material, nameBeforeEdit)) nameBeforeEdit = material.Name;
        else
        {
            material.Name = nameBeforeEdit;
            IconStatus.Text = "Material names must be nonempty and unique, so the old name was kept.";
        }
        document.RefreshRawFlags();
    }

    private async void GenerateIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits()) return;
        if (MaterialGrid.SelectedItem is not Material item || string.IsNullOrWhiteSpace(item.Name))
            MessageBox.Show(this, "Select a named material first.", "Generate icon");
        else if (item.Icon.Length == 0 || MessageBox.Show(this, $"Replace the icon for '{item.Name}'?", "Generate icon",
                     MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await GenerateIcons([item]);
    }

    private async void GenerateMissingIcons_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits()) return;
        var missing = document.Materials.Where(m => m.Icon.Length == 0 && !string.IsNullOrWhiteSpace(m.Name)).ToList();
        if (missing.Count == 0) IconStatus.Text = "Every named material already has an icon.";
        else if (MessageBox.Show(this, $"Generate {missing.Count} icon(s) with Claude Code? This counts against your Claude plan's usage limits.",
                     "Generate missing icons", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await GenerateIcons(missing);
    }

    private async Task GenerateIcons(IReadOnlyList<Material> materials)
    {
        var owner = document;
        GenerateIconButton.IsEnabled = GenerateMissingButton.IsEnabled = false;
        try
        {
            for (int i = 0; i < materials.Count && ReferenceEquals(owner, document); i++)
            {
                var material = materials[i];
                IconStatus.Text = $"Drawing {material.Name} ({i + 1} of {materials.Count})...";
                material.Icon = await IconGenerator.GenerateAsync(
                    IconGenerator.Describe(material.Name, material.Notes, owner.RawResource(material.Name)));
            }
            IconStatus.Text = "Done. Save the design to keep the icons.";
        }
        // Installation, sign-in and usage-limit errors all end up here; none of them should close the tool.
        catch (Exception ex)
        {
            IconStatus.Text = "Icon generation stopped.";
            ShowClaudeError(ex, "Could not generate icon");
        }
        finally { GenerateIconButton.IsEnabled = GenerateMissingButton.IsEnabled = true; }
    }

    private void ZoneTerrains_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Zone zone } button && CommitEdits())
            PickTerrains(button, zone.Terrains, value => zone.Terrains = value);
    }

    // A checkable menu of terrain names that writes the comma-separated selection back.
    private void PickTerrains(Button button, string current, Action<string> store)
    {
        var selected = DesignDocument.RuleNames(current).ToList();
        var names = document.Terrains.Select(t => t.Name.Trim()).Where(n => n.Length > 0)
            .Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase);
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var name in names)
        {
            var item = new MenuItem { Header = name, IsCheckable = true, StaysOpenOnClick = true,
                IsChecked = selected.Contains(name, StringComparer.OrdinalIgnoreCase) };
            item.Click += (_, _) =>
            {
                selected.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                if (item.IsChecked) selected.Add(name);
                store(string.Join(", ", selected));
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No named terrains", IsEnabled = false });
        button.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void AddZone_Click(object sender, RoutedEventArgs e) => document.Zones.Add(new Zone());
    private void RemoveZone_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && ZoneGrid.SelectedItem is Zone item && ConfirmRemoval(item.Name)) document.Zones.Remove(item);
    }

    private void TerrainGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        GeneratorHelp.Text = TerrainGrid.SelectedItem is Terrain { Generator: var g } && TileGenerators.Describe(g) is { Length: > 0 } help
            ? help
            : "Select a terrain to see what its generator does. Tiles are drawn in code from the generator, four colours and a detail level; water and sand animate.";
    private void AddBuilding_Click(object sender, RoutedEventArgs e) => document.Buildings.Add(new Building());
    private void AddProcess_Click(object sender, RoutedEventArgs e) => document.Processes.Add(new Process());
    private void AddMonster_Click(object sender, RoutedEventArgs e) => document.Monsters.Add(new Monster());
    private void AddMaterial_Click(object sender, RoutedEventArgs e) => document.Materials.Add(new Material());

    private void RemoveMaterial_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits() || MaterialGrid.SelectedItem is not Material item) return;
        var user = document.Processes.FirstOrDefault(p =>
            Ingredient.Parse(p.Inputs).Concat(Ingredient.Parse(p.Outputs))
                .Any(x => string.Equals(x.Material, item.Name.Trim(), StringComparison.OrdinalIgnoreCase)));
        if (user is not null)
            MessageBox.Show(this, $"'{item.Name}' is used by process '{user.Name}'. Change that process first.",
                "Material in use", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (document.RawResource(item.Name) is not null)
            MessageBox.Show(this, $"'{item.Name}' is a raw resource. Untick Raw resource first.",
                "Material in use", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (ConfirmRemoval(item.Name)) document.Materials.Remove(item);
    }

    private BuildingArtView? artView;

    private void BuildingGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowArt();

    private void ShowArt()
    {
        var building = BuildingGrid.SelectedItem as Building;
        BuildingArtView.TryCreate(building?.Art, out artView, out _);
        ArtPreview.Source = artView?.Image;
        ArtStatus.Text = building is null ? "Select a building to see its art."
            : building.Art is null ? "No art yet."
            : building.Art.Width != building.Width * BuildingArt.UnitsPerTile || building.Art.Height != building.Height * BuildingArt.UnitsPerTile
                ? "The footprint has changed since this art was drawn. Generate it again." : "";
    }

    private async void GenerateArt_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitEdits()) return;
        if (BuildingGrid.SelectedItem is not Building building || string.IsNullOrWhiteSpace(building.Name) ||
            building.Width is < 1 or > 16 || building.Height is < 1 or > 16)
        {
            MessageBox.Show(this, "Select a named building between 1 x 1 and 16 x 16 tiles first.", "Generate art");
            return;
        }
        GenerateArtButton.IsEnabled = false;
        ArtStatus.Text = $"Drawing {building.Name}... this can take a few minutes.";
        try
        {
            building.Art = await BuildingArtGenerator.GenerateAsync(building, ArtFeedbackBox.Text);
            ShowArt();
            if (ReferenceEquals(BuildingGrid.SelectedItem, building)) ArtStatus.Text = "Done. Save the design to keep it.";
        }
        // Installation, sign-in and usage-limit errors all end up here; none of them should close the tool.
        catch (Exception ex)
        {
            ArtStatus.Text = "Art generation stopped.";
            ShowClaudeError(ex, "Could not generate art");
        }
        finally { GenerateArtButton.IsEnabled = true; }
    }

    private void RemoveArt_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && BuildingGrid.SelectedItem is Building { Art: not null } building && ConfirmRemoval($"the art for {building.Name}"))
        {
            building.Art = null;
            ShowArt();
        }
    }

    private void ShowClaudeError(Exception ex, string title) =>
        MessageBox.Show(this, $"{ex.Message}\n\nThe tool needs Claude Code installed and signed in: run 'claude auth login' in a terminal. " +
            "After installing it, restart the tool.", title, MessageBoxButton.OK, MessageBoxImage.Error);

    private void EditIngredients_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Process process, Tag: string field } || !CommitEdits()) return;
        var inputs = field == "Inputs";
        var dialog = new IngredientsDialog(inputs ? "Inputs" : "Outputs", inputs ? process.Inputs : process.Outputs,
            document.Materials.Select(x => x.Name.Trim()).Where(x => x.Length > 0))
        { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (inputs) process.Inputs = dialog.Result; else process.Outputs = dialog.Result;
        ProcessGrid.Items.Refresh();
    }

    private bool ConfirmRemoval(string name) =>
        MessageBox.Show(this, $"Remove {name}?", "Confirm removal", MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    private void RemoveTerrain_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && TerrainGrid.SelectedItem is Terrain item && ConfirmRemoval(item.Name)) document.Terrains.Remove(item);
    }
    private void RemoveBuilding_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && BuildingGrid.SelectedItem is Building item && ConfirmRemoval(item.Name)) document.Buildings.Remove(item);
    }
    private void RemoveProcess_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && ProcessGrid.SelectedItem is Process item && ConfirmRemoval(item.Name)) document.Processes.Remove(item);
    }
    private void RemoveMonster_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && MonsterGrid.SelectedItem is Monster item && ConfirmRemoval(item.Name)) document.Monsters.Remove(item);
    }

    private void CopyPrompt(string kind, string name, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(name) || width <= 0 || height <= 0)
        {
            MessageBox.Show(this, "Enter a name and positive image dimensions first.", "Image prompt");
            return;
        }
        var prompt = $"Create an original {kind} game asset for a top-down 2D industrial tower-defense game: {name}. " +
            $"Use a consistent slightly cartoony, chunky, expressive style with a clear silhouette. " +
            $"Target {width} x {height} pixels. No text, logo, or copied characters or assets. " +
            "Save the image as a file I can import into my design tool.";
        try
        {
            Clipboard.SetText(prompt);
            MessageBox.Show(this, "Prompt copied. Paste it into Copilot, then import the original image here. " +
                "The tool does not crop or modify generated images.", "Image prompt");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            MessageBox.Show(this, ex.Message, "Could not copy prompt", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BuildingPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && BuildingGrid.SelectedItem is Building item) CopyPrompt("building", item.Name, item.ImageWidth, item.ImageHeight);
    }
    private void MonsterPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && MonsterGrid.SelectedItem is Monster item) CopyPrompt("monster", item.Name, item.ImageWidth, item.ImageHeight);
    }

    private string? ChooseImage()
    {
        var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*",
            Title = "Choose original image" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private void BuildingImage_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && BuildingGrid.SelectedItem is Building item && ChooseImage() is string path)
        {
            item.ImagePath = path;
            BuildingGrid.Items.Refresh();
        }
    }
    private void MonsterImage_Click(object sender, RoutedEventArgs e)
    {
        if (CommitEdits() && MonsterGrid.SelectedItem is Monster item && ChooseImage() is string path)
        {
            item.ImagePath = path;
            MonsterGrid.Items.Refresh();
        }
    }
}
