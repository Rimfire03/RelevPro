using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RelevPro.ViewModels.Releves;

namespace RelevPro.Services;

/// <summary>Impression de la feuille de saisie en cours : cases vides à remplir à la main, tableau étiré sur toute la page. Les lignes sont
/// réparties sur le nombre de feuilles demandé par la vue (1 par défaut), sans couper une section quand c'est évitable.</summary>
public static class SheetPrinter
{
    /// <summary>Une ligne imprimable : titre, unité, section, et pour chaque colonne le texte déjà saisi et si la case est à remplir.</summary>
    /// <summary>Essais : reçoit les pages à la place de l'imprimante (réglé par réflexion par le banc d'essai).</summary>
    internal static Action<Visual>? TestPreview;

    public sealed record PrintLine(string Title, string Unit, string Groupe, string[] Texts, bool[] Active);

    /// <summary>Lignes de la page de saisie affichée (valeurs saisies : relevé ou « ✓ » pour une tâche cochée).</summary>
    public static List<PrintLine> From(IEnumerable<LineRow> rows) => rows.Select(r => new PrintLine(r.Title, r.Unit, r.Groupe,
        r.Cells.Select(c => !c.Active ? "" : r.IsTask ? (c.IsDone ? "✓" : "") : c.Text).ToArray(), r.Cells.Select(c => c.Active).ToArray())).ToList();

    /// <param name="preview">Si renseigné : reçoit la page au lieu de l'envoyer à l'imprimante (A4, sans boîte d'impression) ; sert aux essais.</param>
    public static void Print(string title, string period, IReadOnlyList<string> headers, IReadOnlyList<PrintLine> rows, bool landscape, int sheets = 1, Action<Visual>? preview = null)
    {
        preview ??= TestPreview;
        var pd = new PrintDialog();
        pd.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (preview is null && pd.ShowDialog() != true) return;

        const double margin = 28;
        // la boîte d'impression peut remettre l'orientation par défaut de l'imprimante : on la réimpose après le choix de l'utilisateur
        pd.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        var pw = preview is null && pd.PrintableAreaWidth > 100 ? pd.PrintableAreaWidth : (landscape ? 1122 : 793);
        var ph = preview is null && pd.PrintableAreaHeight > 100 ? pd.PrintableAreaHeight : (landscape ? 793 : 1122);
        if (landscape != pw > ph) (pw, ph) = (ph, pw); // zone imprimable encore donnée dans l'autre orientation
        var w = pw - 2 * margin; var h = ph - 2 * margin;

        // ligne sans aucune case à remplir sur la période : inutile de l'imprimer
        rows = rows.Where(r => r.Active.Any(a => a)).ToList();
        var chunks = Split(rows, Math.Clamp(sheets, 1, 10));
        var pages = chunks.Select((c, i) => BuildPage(chunks.Count > 1 ? $"{title}" : title, chunks.Count > 1 ? $"{period} - feuille {i + 1}/{chunks.Count}" : period, headers, c, landscape, pw, ph, w, h, margin)).ToList();
        if (preview is not null) { foreach (var pg in pages) preview(pg); return; }
        pd.PrintDocument(new PagesPaginator(pages, new Size(pw, ph)), $"{title} {period}");
    }

    /// <summary>Répartit les lignes sur <paramref name="count"/> feuilles de taille voisine ; une coupure tombe de préférence entre deux sections.</summary>
    private static List<List<PrintLine>> Split(IReadOnlyList<PrintLine> rows, int count)
    {
        count = Math.Min(count, Math.Max(1, rows.Count));
        var result = new List<List<PrintLine>>();
        var start = 0;
        for (var k = 1; k <= count; k++)
        {
            var end = k == count ? rows.Count : (int)Math.Round((double)rows.Count * k / count);
            end = Math.Max(end, start + 1);
            // coupure déplacée à la fin de la section voisine la plus proche (dans la limite du tiers d'une feuille)
            if (k < count)
            {
                var slack = Math.Max(1, rows.Count / count / 3);
                for (var d = 0; d <= slack; d++)
                {
                    if (end + d < rows.Count && end + d > start && rows[end + d - 1].Groupe != rows[end + d].Groupe) { end += d; break; }
                    if (end - d > start && end - d < rows.Count && rows[end - d - 1].Groupe != rows[end - d].Groupe) { end -= d; break; }
                }
            }
            if (start >= rows.Count) break;
            result.Add(rows.Skip(start).Take(end - start).ToList());
            start = end;
        }
        return result;
    }

    private sealed class PagesPaginator : DocumentPaginator
    {
        private readonly List<Grid> _pages; private Size _size;
        public PagesPaginator(List<Grid> pages, Size size) { _pages = pages; _size = size; }
        public override DocumentPage GetPage(int pageNumber) => new(_pages[pageNumber], _size, new Rect(_size), new Rect(_size));
        public override bool IsPageCountValid => true;
        public override int PageCount => _pages.Count;
        public override Size PageSize { get => _size; set => _size = value; }
        public override IDocumentPaginatorSource? Source => null;
    }

    private static Grid BuildPage(string title, string period, IReadOnlyList<string> headers, IReadOnlyList<PrintLine> rows, bool landscape,
        double pw, double ph, double w, double h, double margin)
    {
        // police la plus grande que la hauteur d'une ligne permet (deux lignes de texte tiennent encore)
        var rowH = (h - 50) / (rows.Count + 1.5);
        var font = Math.Clamp(rowH * 0.42, 8, 24);

        // colonnes Ligne et Section : largeur selon le texte, plafonnée ; la police baisse jusqu'à ce que tous les textes tiennent dans leur cellule
        // feuille mensuelle (portrait, peu de colonnes) : le nom de la ligne tient sur une seule ligne ; feuille hebdomadaire : retour à la ligne au-delà de 30 %
        var singleLine = !landscape;
        double lineCap = w * (singleLine ? 0.7 : 0.3), secCap = w * 0.25;
        var lineTexts = rows.Select(r => r.Unit.Length > 0 ? $"{r.Title} ({r.Unit})" : r.Title).ToList();
        var groups = new List<(string Text, int Rows)>();
        for (var r = 0; r < rows.Count;)
        {
            var end = r;
            while (end + 1 < rows.Count && rows[end + 1].Groupe == rows[r].Groupe && rows[r].Groupe.Length > 0) end++;
            if (rows[r].Groupe.Length > 0) groups.Add((rows[r].Groupe, end - r + 1));
            r = end + 1;
        }
        static TextBlock Probe(string t, double f, bool bold) => new() { Text = t, FontSize = f, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        static double Natural(string t, double f, bool bold) { var tb = Probe(t, f, bold); tb.TextWrapping = TextWrapping.NoWrap; tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return tb.DesiredSize.Width + 18; }
        static double Needed(string t, double f, bool bold, double colWidth) { var tb = Probe(t, f, bold); tb.Measure(new Size(Math.Max(10, colWidth - 10), double.PositiveInfinity)); return tb.DesiredSize.Height + 6; }
        double lineW = 0, secW = 0;
        bool Fits(double f)
        {
            lineW = Math.Min(lineCap, lineTexts.Count == 0 ? 0 : lineTexts.Max(t => Natural(t, f, false)));
            secW = Math.Max(Natural("Section", f, true), Math.Min(secCap, groups.Count == 0 ? 0 : groups.Max(g => Natural(g.Text, f, true))));
            lineW = Math.Max(lineW, Natural("Ligne", f, true));
            if (groups.Any(g => Natural(g.Text, f, true) > secCap)) return false; // la section tient toujours sur une seule ligne
            var avail = (h - (f + 5) * 1.4 - 8 - f * 2.4) / Math.Max(1, rows.Count); // hauteur d'une ligne après titre et en-têtes
            if (singleLine && lineTexts.Any(t => Natural(t, f, false) > lineCap)) return false; // une ligne : le texte entier doit tenir
            return lineTexts.All(t => Needed(t, f, false, lineW) <= avail) && groups.All(g => Needed(g.Text, f, true, secW) <= avail * g.Rows);
        }
        while (font > 6 && !Fits(font)) font -= 0.5;
        Fits(font);
        var root = new Grid { Width = w, Height = h, Background = Brushes.White };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(new TextBlock
        {
            Text = $"{title} {period}", FontSize = Math.Min(font + 5, 26), TextWrapping = TextWrapping.Wrap, MaxWidth = w, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center
        });

        var withSection = rows.Any(r => r.Groupe.Length > 0);
        var offset = withSection ? 2 : 1; // colonnes avant les périodes
        var grid = new Grid();
        Grid.SetRow(grid, 1);
        if (withSection) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(secW) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(lineW) });
        foreach (var _ in headers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in rows) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = font * 2.2 });

        void Put(int r, int c, string text, bool header = false, bool black = false, double top = 0.7, int span = 1, bool bold = false, bool tint = false, double maxText = double.PositiveInfinity, bool noWrap = false)
        {
            var b = new Border
            {
                BorderBrush = Brushes.Black, BorderThickness = new Thickness(0.7, top, 0.7, 0.7), Padding = new Thickness(3, 2, 3, 2),
                Background = header ? new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)) : black ? Brushes.Black : tint ? new SolidColorBrush(Color.FromRgb(0xEE, 0xEF, 0xF1)) : Brushes.White,
                Child = new TextBlock
                {
                    Text = text, FontSize = font, FontWeight = header ? FontWeights.SemiBold : bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = noWrap ? TextWrapping.NoWrap : TextWrapping.Wrap, MaxWidth = maxText,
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
            if (withSection) Put(r + 1, 0, rows[r].Groupe, top: thick, span: end - r + 1, bold: true, tint: true, maxText: secW - 10, noWrap: true);
            for (var k = r; k <= end; k++)
            {
                var row = rows[k];
                var rowTop = k == r ? thick : 0.7;
                Put(k + 1, offset - 1, row.Unit.Length > 0 ? $"{row.Title} ({row.Unit})" : row.Title, top: rowTop, maxText: lineW - 14, noWrap: singleLine);
                for (var i = 0; i < headers.Count; i++)
                {
                    // case noire : rien à saisir ; valeur déjà saisie (ou tâche cochée) imprimée ; sinon case vide à remplir à la main
                    var active = i < row.Active.Length && row.Active[i];
                    Put(k + 1, offset + i, active && i < row.Texts.Length ? row.Texts[i] : "", black: !active, top: rowTop);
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
        return page;
    }
}
