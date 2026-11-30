using System.Windows;
using System.Windows.Controls;

namespace RelevPro.Services;

/// <summary>Fenêtre de message unique de l'application (même apparence que la boîte « Anomalie de saisie ») : remplace MessageBox.</summary>
public static class Popup
{
    /// <summary>Message à plusieurs boutons (empilés) : retourne l'index du bouton choisi, ou -1 si fermée sans choix.
    /// Le premier bouton est le bouton par défaut (Entrée), le dernier répond à Échap.</summary>
    public static int Choice(Window? owner, string title, string message, params string[] buttons)
    {
        owner ??= Application.Current?.MainWindow is { IsVisible: true } mw ? mw : null;
        var result = -1;
        var window = new Window
        {
            Title = title, Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 340, MaxWidth = 560, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner is null
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        // shortcut: texte long (ex. détail d'erreur) : défilement au-delà de 480 px de haut
        panel.Children.Add(new ScrollViewer
        {
            MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14),
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        });
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = new Button { Content = buttons[i], Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 6), IsDefault = i == 0, IsCancel = i == buttons.Length - 1 };
            if (Application.Current?.TryFindResource(i == 0 ? "PrimaryButton" : "SecondaryButton") is Style style) b.Style = style;
            b.Click += (_, _) => { result = index; window.Close(); };
            panel.Children.Add(b);
        }
        window.Content = panel;
        window.ShowDialog();
        return result;
    }

    /// <summary>Remplace <see cref="MessageBox.Show(string, string, MessageBoxButton, MessageBoxImage)"/> avec l'apparence de l'application.</summary>
    public static MessageBoxResult Show(Window? owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
    {
        var (labels, results) = buttons switch
        {
            MessageBoxButton.YesNo => (new[] { "Oui", "Non" }, new[] { MessageBoxResult.Yes, MessageBoxResult.No }),
            MessageBoxButton.YesNoCancel => (new[] { "Oui", "Non", "Annuler" }, new[] { MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel }),
            MessageBoxButton.OKCancel => (new[] { "OK", "Annuler" }, new[] { MessageBoxResult.OK, MessageBoxResult.Cancel }),
            _ => (new[] { "OK" }, new[] { MessageBoxResult.OK })
        };
        var i = Choice(owner, title, message, labels);
        return i < 0 ? results[^1] : results[i]; // fermée sans choix : dernier bouton (Non / Annuler / OK)
    }

    public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(null, message, title, buttons, image);
}
