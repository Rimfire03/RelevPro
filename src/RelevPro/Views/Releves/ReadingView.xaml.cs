using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using RelevPro.Services;
using RelevPro.ViewModels.Releves;

namespace RelevPro.Views.Releves;

public partial class ReadingView : UserControl
{
    /// <summary>Colonnes de saisie ajoutées dynamiquement (une par semaine / période), à retirer au prochain changement.</summary>
    private readonly List<DataGridColumn> _dynamic = new();
    private const int FirstDynamicIndex = 3; // après Section, Ligne, Récurrence

    public ReadingView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ReadingViewModel o) { o.ColumnsChanged -= RebuildColumns; o.PropertyChanged -= OnVmChanged; }
            if (e.NewValue is ReadingViewModel n) { n.ColumnsChanged += RebuildColumns; n.PropertyChanged += OnVmChanged; LoadHidden(n.ViewId); RebuildColumns(); ApplySectionColumn(); }
        };
        SaisieGrid.PreviewMouseRightButtonUp += OnHeaderRightClick;
        SaisieGrid.PreviewKeyDown += OnGridKey;
        SaisieGrid.GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is not (TextBox or CheckBox) || e.NewFocus is not FrameworkElement fe) return;
            if (fe.FindAncestor<DataGridCell>()?.Column is { } c) _lastCol = SaisieGrid.Columns.IndexOf(c);
            if (fe.DataContext is LineRow lr && !ReferenceEquals(SaisieGrid.SelectedItem, lr)) SaisieGrid.SelectedItem = lr; // la ligne sélectionnée suit le focus (boutons Modifier / Dupliquer / Déplacer)
        };
    }

    private void OnVmChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReadingViewModel.HasSections)) ApplySectionColumn();
    }

    /// <summary>La colonne « Section » (première) n'apparaît que si une ligne de la vue en utilise une (et si l'utilisateur ne l'a pas masquée).</summary>
    private void ApplySectionColumn()
    {
        if (DataContext is not ReadingViewModel vm || SaisieGrid.Columns.Count == 0) return;
        SaisieGrid.Columns[0].Visibility = vm.HasSections && !_hidden.Contains(SaisieGrid.Columns[0].Header?.ToString() ?? "") ? Visibility.Visible : Visibility.Collapsed;
    }

    private int _lastCol = -1; // dernière colonne de saisie où le focus s'est trouvé

    /// <summary>Flèches avec le focus sur la grille elle-même (clic sur une ligne, une section, une récurrence...) et non dans une case de saisie :
    /// le focus entre dans la case de saisie voisine de la ligne sélectionnée (dans la dernière colonne utilisée, sinon la première).</summary>
    private void OnGridKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox or CheckBox || _dynamic.Count == 0) return;
        var (dr, dc) = e.Key switch { Key.Down => (1, 0), Key.Up => (-1, 0), Key.Right => (0, 1), Key.Left => (0, -1), _ => (0, 0) };
        if (dr == 0 && dc == 0) return;
        var col = _lastCol >= 0 ? _lastCol : SaisieGrid.Columns.IndexOf(_dynamic[0]) - (dc == 0 ? 0 : 1);
        if (dc == 0 && _lastCol < 0) dc = 0;
        var row = SaisieGrid.SelectedIndex;
        if (dr == 0) { if (row < 0) row = 0; dc = Math.Sign(dc); }
        else if (row < 0) row = dr > 0 ? -1 : SaisieGrid.Items.Count;
        FocusNeighbour(SaisieGrid, row, col, dr, dc);
        e.Handled = true;
    }

    /// <summary>En-têtes (titres) des colonnes masquées par l'utilisateur, conservés quand les colonnes de période sont recréées.</summary>
    private readonly HashSet<string> _hidden = new();

    /// <summary>Colonnes fixes masquées lors d'une session précédente (mémorisées par utilisateur).</summary>
    private void LoadHidden(int viewId)
    {
        _hidden.Clear();
        foreach (var n in ColumnPrefs.Hidden(viewId)) _hidden.Add(n);
        foreach (var c in SaisieGrid.Columns.Where(c => !_dynamic.Contains(c)))
            c.Visibility = _hidden.Contains(c.Header?.ToString() ?? "") ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Clic droit sur le bandeau des titres : liste cochable des colonnes à afficher ou masquer.</summary>
    private void OnHeaderRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<System.Windows.Controls.Primitives.DataGridColumnHeader>() is null) return;
        var menu = new ContextMenu();
        foreach (var col in SaisieGrid.Columns)
        {
            if (col == SaisieGrid.Columns[0] && DataContext is ReadingViewModel { HasSections: false }) continue; // pas de section : rien à afficher ni masquer
            var c = col; var name = c.Header?.ToString() ?? "";
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = c.Visibility == Visibility.Visible, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                if (!item.IsChecked && SaisieGrid.Columns.Count(x => x.Visibility == Visibility.Visible) <= 1) { item.IsChecked = true; return; } // garde au moins une colonne
                c.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                if (item.IsChecked) _hidden.Remove(name); else _hidden.Add(name);
                if (DataContext is ReadingViewModel vm && !_dynamic.Contains(c)) // seules les colonnes fixes sont mémorisées (les semaines changent)
                    ColumnPrefs.Save(vm.ViewId, SaisieGrid.Columns.Where(x => !_dynamic.Contains(x) && x.Visibility != Visibility.Visible).Select(x => x.Header?.ToString() ?? ""));
            };
            menu.Items.Add(item);
        }
        menu.PlacementTarget = SaisieGrid; menu.IsOpen = true;
        e.Handled = true;
    }

    private void RebuildColumns()
    {
        if (DataContext is not ReadingViewModel vm) return;
        foreach (var c in _dynamic) SaisieGrid.Columns.Remove(c);
        _dynamic.Clear();
        for (var i = 0; i < vm.ColumnHeaders.Count; i++)
        {
            var col = new DataGridTemplateColumn { Header = vm.ColumnHeaders[i], Width = 100, CellTemplate = CellTemplate(i) };
            if (_hidden.Contains(vm.ColumnHeaders[i])) col.Visibility = Visibility.Collapsed;
            SaisieGrid.Columns.Insert(FirstDynamicIndex + i, col);
            _dynamic.Add(col);
        }
    }

    /// <summary>Déplace le focus vers une case voisine saisissable (<paramref name="dRow"/> / <paramref name="dCol"/> = -1, 0 ou 1) : Entrée (ligne
    /// suivante) et flèches du clavier. Les cases non saisissables (période inactive, future) sont sautées. La sauvegarde est différée puis recharge
    /// les lignes (nouveaux contrôles) : on attend donc l'inactivité avant de chercher la case cible.</summary>
    private static void Navigate(FrameworkElement source, int dRow, int dCol)
    {
        var grid = source.FindAncestor<DataGrid>();
        var row = source.FindAncestor<DataGridRow>();
        var column = source.FindAncestor<DataGridCell>()?.Column;
        if (grid is null || row is null || column is null || (dRow == 0 && dCol == 0)) return;
        var rowIndex = row.GetIndex(); var colIndex = grid.Columns.IndexOf(column);
        grid.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => FocusNeighbour(grid, rowIndex, colIndex, dRow, dCol)));
    }

    private static void FocusNeighbour(DataGrid grid, int rowIndex, int colIndex, int dRow, int dCol)
    {
        for (int r = rowIndex + dRow, c = colIndex + dCol; r >= 0 && r < grid.Items.Count && c >= 0 && c < grid.Columns.Count; r += dRow, c += dCol)
        {
            var col = grid.Columns[c];
            if (col is not DataGridTemplateColumn || col.Visibility != Visibility.Visible) { if (dRow == 0) continue; else break; }
            grid.ScrollIntoView(grid.Items[r], col);
            grid.UpdateLayout();
            if (grid.ItemContainerGenerator.ContainerFromIndex(r) is not DataGridRow container || col.GetCellContent(container) is not { } content) continue;
            if (FindFocusable(content) is { } target)
            {
                target.Focus();
                if (target is TextBox tb) tb.SelectAll();
                return;
            }
        }
    }

    /// <summary>Contrôle saisissable de la case : champ de saisie (compteur) ou case à cocher (tâche), visible et actif.</summary>
    private static FrameworkElement? FindFocusable(DependencyObject d)
    {
        if (d is TextBox { IsVisible: true, IsEnabled: true } t) return t;
        if (d is CheckBox { IsVisible: true, IsEnabled: true } c) return c;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindFocusable(VisualTreeHelper.GetChild(d, i)) is { } f) return f;
        return null;
    }

    /// <summary>Touche de navigation → (ligne, colonne). Gauche / droite ne quittent un champ que si le curseur est au bord (ou tout le texte est sélectionné).</summary>
    private static bool TryNavigate(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement el) return false;
        var (dr, dc) = e.Key switch { Key.Enter => (1, 0), Key.Down => (1, 0), Key.Up => (-1, 0), Key.Left => (0, -1), Key.Right => (0, 1), _ => (0, 0) };
        if (dr == 0 && dc == 0) return false;
        if (sender is TextBox tb && dc != 0)
        {
            var allSelected = tb.Text.Length > 0 && tb.SelectionLength == tb.Text.Length;
            var atEdge = dc < 0 ? tb.SelectionStart == 0 && tb.SelectionLength == 0 : tb.SelectionStart == tb.Text.Length && tb.SelectionLength == 0;
            if (!allSelected && !atEdge && tb.Text.Length > 0) return false; // laisser déplacer le curseur dans le texte
        }
        (sender as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); // enregistre la valeur avant de partir
        Navigate(el, dr, dc);
        e.Handled = true;
        return true;
    }

    private static DataTemplate CellTemplate(int i)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetBinding(Panel.BackgroundProperty, new Binding($"Cells[{i}].Background"));

        var box = new FrameworkElementFactory(typeof(TextBox));
        box.SetBinding(TextBox.TextProperty, new Binding($"Cells[{i}].Text") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
        box.SetBinding(UIElement.VisibilityProperty, new Binding($"Cells[{i}].BoxVisibility"));
        box.SetBinding(Control.BackgroundProperty, new Binding($"Cells[{i}].BoxBackground"));
        box.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right);
        box.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        box.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 2, 3, 2));
        box.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0)); // le style du thème (padding 8,7) rogne le texte dans une ligne de 34 px
        box.SetValue(FrameworkElement.MinHeightProperty, 0.0);
        box.SetBinding(FrameworkElement.ToolTipProperty, new Binding($"Cells[{i}].Tip"));
        // clic droit : menu standard du champ (couper / copier / coller) + « Valider cette valeur » quand la case est aberrante.
        // Le menu est posé une fois au chargement de la case et sa dernière entrée est affichée selon la case au moment de l'ouverture.
        box.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
        {
            if (s is not TextBox tb || tb.ContextMenu is not null) return;
            var validate = new MenuItem { Header = "Valider cette valeur (la marquer normale)" };
            var separator = new Separator();
            validate.Click += (_, _) => { if (tb.DataContext is LineRow r && i < r.Cells.Count) r.Owner.ValidateReading(r.Cells[i]); };
            var menu = new ContextMenu();
            foreach (var cmd in new RoutedUICommand[] { ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste })
                menu.Items.Add(new MenuItem { Command = cmd, CommandTarget = tb });
            menu.Items.Add(separator); menu.Items.Add(validate);
            menu.Opened += (_, _) =>
            {
                var aberrant = tb.DataContext is LineRow r && i < r.Cells.Count && r.Cells[i].Aberrant;
                separator.Visibility = validate.Visibility = aberrant ? Visibility.Visible : Visibility.Collapsed;
            };
            tb.ContextMenu = menu;
        }));
        box.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) => TryNavigate(s, e)));
        grid.AppendChild(box);

        var check = new FrameworkElementFactory(typeof(CheckBox));
        // OneWay + Click : un binding TwoWay dans une ligne de DataGrid est retenu par le BindingGroup de la ligne (jamais écrit tant que la
        // ligne n'est pas validée) : la case semblait cochée mais n'était pas enregistrée, puis se décochait au rechargement.
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding($"Cells[{i}].IsDone") { Mode = BindingMode.OneWay });
        check.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            if (s is CheckBox cb && cb.DataContext is LineRow row && i < row.Cells.Count) row.Cells[i].IsDone = cb.IsChecked == true;
        }));
        check.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) => TryNavigate(s, e))); // flèches ; Espace coche / décoche
        check.SetBinding(UIElement.VisibilityProperty, new Binding($"Cells[{i}].CheckVisibility"));
        check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.AppendChild(check);

        var blank = new FrameworkElementFactory(typeof(TextBlock));
        blank.SetBinding(TextBlock.TextProperty, new Binding($"Cells[{i}].Blank"));
        blank.SetBinding(UIElement.VisibilityProperty, new Binding($"Cells[{i}].BlankVisibility"));
        blank.SetValue(TextBlock.ForegroundProperty, Brushes.Gray);
        blank.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        blank.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.AppendChild(blank);

        return new DataTemplate { VisualTree = grid };
    }
}
