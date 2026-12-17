using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace VibeGame.DesignTool;

public partial class IngredientsDialog : Window
{
    private readonly ObservableCollection<Ingredient> items;

    public string Result { get; private set; } = "";

    public IngredientsDialog(string title, string current, IEnumerable<string> materials)
    {
        InitializeComponent();
        Title = title;
        MaterialColumn.ItemsSource = materials.ToList();
        items = new ObservableCollection<Ingredient>(Ingredient.Parse(current));
        Grid.ItemsSource = items;
    }

    private void Add_Click(object sender, RoutedEventArgs e) => items.Add(new Ingredient());

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is Ingredient item) items.Remove(item);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!Grid.CommitEdit(DataGridEditingUnit.Cell, true) || !Grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
        var text = Ingredient.Format(items);
        if (!DesignDocument.ValidMaterials(text))
        {
            MessageBox.Show(this, "Add at least one material. Each must be chosen once with a positive whole quantity.",
                "Invalid ingredients", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result = text;
        DialogResult = true;
    }
}
