using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RelevPro.ViewModels.Releves;

namespace RelevPro.Services;

/// <summary>Impression de la feuille de saisie en cours : cases vides à remplir à la main, tableau étiré sur toute la page.
/// shortcut: une seule page ; au-delà d'environ 40 lignes la hauteur des cases devient petite, à paginer si besoin.</summary>
public static class SheetPrinter
{
    public static void Print(string title, string period, IReadOnlyList<string> headers, IReadOnlyList<LineRow> rows, bool landscape)
    {
        var pd = new PrintDialog();
        pd.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (pd.ShowDialog() != true) return;

        const double margin = 28;
        // la boîte d'impression peut remettre l'orientation par défaut de l'imprimante : on la réimpose après le choix de l'utilisateur
        pd.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        var pw = pd.PrintableAreaWidth > 100 ? pd.PrintableAreaWidth : (landscape ? 1122 : 793);
        var ph = pd.PrintableAreaHeight > 100 ? pd.PrintableAreaHeight : (landscape ? 793 : 1122);
        if (landscape != pw > ph) (pw, ph) = (ph, pw); // zone imprimable encore donnée dans l'autre orientation
        var w = pw - 2 * margin; var h = ph - 2 * margin;

        // ligne sans aucune case à remplir sur la période : inutile de l'imprimer
        rows = rows.Where(r => r.Cells.Any(c => c.Active)).ToList();
        // police la plus grande que la hauteur d'une ligne permet (deux lignes de texte tiennent encore)
        var rowH = (h - 50) / (rows.Count + 1.5);
        var font = Math.Clamp(rowH * 0.42, 8, 24);
        var root = new Grid { Width = w, Height = h, Background = Brushes.White };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(new TextBlock
        {
            Text = $"{title} - {period}", FontSize = font + 5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center
        });

        var withSection = rows.Any(r => r.Groupe.Length > 0);
        var offset = withSection ? 2 : 1; // colonnes avant les périodes
        var grid = new Grid();
        Grid.SetRow(grid, 1);
        if (withSection) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // largeur selon le texte (plafonnée à 30 % : au-delà, le texte passe à la ligne)
        foreach (var _ in headers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in rows) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = font * 2.2 });

        void Put(int r, int c, string text, bool header = false, bool black = false, double top = 0.7, int span = 1, bool bold = false, bool tint = false, double maxText = double.PositiveInfinity)
        {
            var b = new Border
            {
                BorderBrush = Brushes.Black, BorderThickness = new Thickness(0.7, top, 0.7, 0.7), Padding = new Thickness(3, 2, 3, 2),
                Background = header ? new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)) : black ? Brushes.Black : tint ? new SolidColorBrush(Color.FromRgb(0xEE, 0xEF, 0xF1)) : Brushes.White,
                Child = new TextBlock
                {
                    Text = text, FontSize = font, FontWeight = header ? FontWeights.SemiBold : bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, MaxWidth = maxText,
                    TextAlignment = c >= offset ? TextAlignment.Center : TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brushes.Black
                }
            };
            Grid.SetRow(b, r); Grid.SetColumn(b, c); if (span > 1) Grid.SetRowSpan(b, span);
            grid.Children.Add(b);
        }

        if (withSection) Put(0, 0, "Section", true);
        Put(0, offset - 1, "Ligne", true);
        for (var i = 0; i < headers.Count; i++) Put(0, offset + i, headers[i], true);
        // sections : un trait épais sépare les groupes, et la cellule « Section » est fusionnée sur toutes les lignes du groupe
        for (var r = 0; r < rows.Count;)
        {
            var end = r;
            while (end + 1 < rows.Count && rows[end + 1].Groupe == rows[r].Groupe && rows[r].Groupe.Length > 0) end++;
            var thick = r > 0 && (rows[r].Groupe.Length > 0 || rows[r - 1].Groupe.Length > 0) ? 2.2 : 0.7; // trait épais entre deux groupes
            if (withSection) Put(r + 1, 0, rows[r].Groupe, top: thick, span: end - r + 1, bold: true, tint: true);
            for (var k = r; k <= end; k++)
            {
                var row = rows[k];
                var rowTop = k == r ? thick : 0.7;
                Put(k + 1, offset - 1, row.Unit.Length > 0 ? $"{row.Title} ({row.Unit})" : row.Title, top: rowTop, maxText: w * 0.3);
                for (var i = 0; i < headers.Count; i++)
                {
                    var cell = i < row.Cells.Count ? row.Cells[i] : null;
                    // case noire : rien à saisir ; valeur déjà saisie (ou tâche cochée) imprimée ; sinon case vide à remplir à la main
                    var text = cell is null || !cell.Active ? "" : row.IsTask ? (cell.IsDone ? "✓" : "") : cell.Text;
                    Put(k + 1, offset + i, text, black: cell is { Active: false }, top: rowTop);
                }
            }
            r = end + 1;
        }
        root.Children.Add(grid);

        root.Measure(new Size(w, h));
        root.Arrange(new Rect(margin, margin, w, h));
        root.UpdateLayout();
        // le visuel est dessiné dans la zone imprimable : décalage de la marge via un conteneur
        var page = new Grid { Width = pw, Height = ph };
        page.Children.Add(root); root.Margin = new Thickness(margin); root.HorizontalAlignment = HorizontalAlignment.Left; root.VerticalAlignment = VerticalAlignment.Top;
        page.Measure(new Size(pw, ph)); page.Arrange(new Rect(0, 0, pw, ph)); page.UpdateLayout();
        pd.PrintVisual(page, $"Relevé {title} {period}");
    }
}
