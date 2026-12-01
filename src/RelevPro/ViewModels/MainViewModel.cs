using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RelevPro.Core.Models;
using RelevPro.Core.Services;
using RelevPro.Core.Services.Licensing;
using RelevPro.ViewModels.Releves;
using Microsoft.EntityFrameworkCore;

namespace RelevPro.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    public ObservableCollection<NavigationItem> NavigationItems { get; } = new();

    /// <summary>Menu dépliant « Relevés » : ses enfants sont les vues de relevé. Le menu lui-même ouvre la page de gestion des vues.</summary>
    private readonly NavigationItem _viewsMenu;

    public NavigationItem HelpItem { get; } = new("Aide", "❓", () => new HelpViewModel());
    public NavigationItem SettingsItem { get; }
    public NavigationItem NotificationsItem { get; }

    public IReadOnlyList<Site> Sites => App.Sites;
    public bool ShowSiteSelector => App.MultiSiteAvailable;

    public Site? SelectedSite
    {
        get => App.Sites.FirstOrDefault(s => s.Id == App.CurrentSite.Id);
        set
        {
            if (value is null || value.Id == App.CurrentSite.Id) return;
            // Différé : la fenêtre change de modèle de vue, ce qui ne doit pas se faire pendant la mise à jour de la liaison.
            var id = value.Id;
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => App.SwitchSite(id));
        }
    }

    [ObservableProperty] private NavigationItem? _selectedItem;
    [ObservableProperty] private object? _currentViewModel;
    [ObservableProperty] private int _notificationBadge;

    public bool HasNotificationBadge => NotificationBadge > 0;
    partial void OnNotificationBadgeChanged(int value) => OnPropertyChanged(nameof(HasNotificationBadge));

    /// <summary>Logo de l'entreprise en haut de la barre latérale (null si aucun).</summary>
    public System.Windows.Media.ImageSource? LogoImage => App.CompanyLogoImage;

    private readonly Action _onLogoChanged, _onSitesChanged, _onModulesChanged, _onLicenseChanged;

    public MainViewModel()
    {
        _viewsMenu = new NavigationItem("Relevés", "📋", () => new ReadingViewListViewModel(this)) { IsExpanded = true };
        SettingsItem = new NavigationItem("Paramètres", "⚙", () => new SettingsViewModel(this));
        NotificationsItem = new NavigationItem("Notifications", "🔔", () => new TomLine.UI.Wpf.Controls.NotificationCenterView(CenterNotifications, OpenFromNotification,
            "Saisies en retard, saisies à faire sur la période en cours et valeurs forcées récemment."));

        NavigationItems.Add(_viewsMenu);
        RebuildViewItems();
        RefreshNotificationBadge();

        _onLogoChanged = () => OnPropertyChanged(nameof(LogoImage));
        _onSitesChanged = () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(Sites));
            OnPropertyChanged(nameof(SelectedSite));
            OnPropertyChanged(nameof(ShowSiteSelector));
        });
        _onModulesChanged = () => OnPropertyChanged(nameof(ShowSiteSelector));
        _onLicenseChanged = () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(LicenseFooter));
            OnPropertyChanged(nameof(LicenseFooterBrush));
            OnPropertyChanged(nameof(ShowSiteSelector));
        });
        App.CompanyLogoChanged += _onLogoChanged;
        App.SitesChanged += _onSitesChanged;
        App.ModuleVisibilityChanged += _onModulesChanged;
        LicenseManager.Changed += _onLicenseChanged;
    }

    /// <summary>Se détache des événements globaux : à appeler quand ce modèle de vue est remplacé (changement de site).</summary>
    public void Dispose()
    {
        App.CompanyLogoChanged -= _onLogoChanged;
        App.SitesChanged -= _onSitesChanged;
        App.ModuleVisibilityChanged -= _onModulesChanged;
        LicenseManager.Changed -= _onLicenseChanged;
    }

    public string LicenseFooter => LicenseManager.FooterTextWithPosts;

    public System.Windows.Media.Brush LicenseFooterBrush => LicenseManager.FooterIsAlert
        ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF8, 0x71, 0x71))
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));

    /// <summary>Recalcule le nombre de saisies en retard affiché à côté de « Notifications ».</summary>
    public void RefreshNotificationBadge()
    {
        try { NotificationBadge = NotificationService.LateCount(App.Db, DateTime.Today); }
        catch { NotificationBadge = 0; }
    }

    /// <summary>Reconstruit les sous-menus du menu « Relevés » depuis la base (création, renommage, suppression d'une vue).</summary>
    public void RebuildViewItems()
    {
        var selectedViewId = SelectedItem?.ViewId;
        _viewsMenu.Children.Clear();
        var views = App.Db.ReadingViews.AsNoTracking().OrderBy(v => v.Ordre).ThenBy(v => v.Nom).ToList();
        NavigationItem Leaf(RelevPro.Core.Models.ReadingView v) { var id = v.Id; return new NavigationItem(v.Nom, "▫", () => new ReadingViewModel(this, id), viewId: id); }
        foreach (var fam in views.Where(v => v.Famille.Length > 0).GroupBy(v => v.Famille, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var node = new NavigationItem(fam.Key, "📁", () => new ReadingViewListViewModel(this)) { IsExpanded = true };
            foreach (var v in fam) node.Children.Add(Leaf(v));
            _viewsMenu.Children.Add(node);
        }
        foreach (var v in views.Where(v => v.Famille.Length == 0)) _viewsMenu.Children.Add(Leaf(v));
        if (selectedViewId is { } sel)
            SelectedItem = ViewItems().FirstOrDefault(c => c.ViewId == sel) ?? _viewsMenu;
    }

    /// <summary>Feuilles du menu « Relevés » (vues), regroupées ou non par famille.</summary>
    private IEnumerable<NavigationItem> ViewItems() =>
        _viewsMenu.Children.SelectMany(c => c.ViewId is not null ? new[] { c } : c.Children.ToArray());

    /// <summary>Oublie les écrans déjà construits (sauf l'écran affiché) pour qu'ils relisent la base à la prochaine ouverture.</summary>
    public void ResetOtherScreens()
    {
        foreach (var item in NavigationItems)
        {
            if (item != SelectedItem) item.Reset();
            foreach (var child in item.Children)
            {
                if (child != SelectedItem) child.Reset();
                foreach (var leaf in child.Children) if (leaf != SelectedItem) leaf.Reset();
            }
        }
    }

    public void ShowNotifications() => SelectedItem = NotificationsItem;

    /// <summary>Alertes au format du centre de notifications commun (TomLine.Notifications) : seules les saisies en retard
    /// comptent dans la cloche ; les saisies à faire sont des informations et les valeurs aberrantes des avertissements.</summary>
    private IReadOnlyList<TomLine.Notifications.AppNotification> CenterNotifications()
    {
        try { ReadingValidator.RecheckForced(App.Db); } catch { /* base verrouillée : on affiche l'état enregistré */ }
        var items = NotificationService.Build(App.Db, DateTime.Today).Select(n => new TomLine.Notifications.AppNotification(
            $"{n.Level}:{n.ViewId}:{n.Title}",
            n.Level switch { Core.Services.NotificationLevel.Late => TomLine.Notifications.NotificationLevel.Alert, Core.Services.NotificationLevel.Anomaly => TomLine.Notifications.NotificationLevel.Warning, _ => TomLine.Notifications.NotificationLevel.Info },
            n.Title,
            n.ViewName.Length > 0 ? $"{n.ViewName} - {n.Detail}" : n.Detail,
            n.ViewId != 0 ? "view:" + n.ViewId + (n.Date is { } d ? ":" + d.ToString("yyyy-MM-dd") : "") : "",
            CountsInBadge: n.Level == Core.Services.NotificationLevel.Late));
        return TomLine.Notifications.NotificationCenter.Sort(items);
    }

    private void OpenFromNotification(string target)
    {
        if (!target.StartsWith("view:")) return;
        var parts = target[5..].Split(':');
        if (!int.TryParse(parts[0], out var id)) return;
        DateTime? date = parts.Length > 1 && DateTime.TryParseExact(parts[1], "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
        OpenView(id, date);
    }

    /// <summary>Exe renommé « relevpro_&lt;vue&gt;_&lt;récurrence&gt;.exe » (ex. relevpro_cvc_hebdo.exe) : ouvre directement la vue dont le nom
    /// contient &lt;vue&gt; (sans accents ni casse), avec la récurrence donnée si elle est indiquée. Sans correspondance : accueil habituel.</summary>
    public void OpenViewFromExeName(string? exePath, IReadOnlyList<string>? args = null)
    {
        // raccourci : « RelevPro.exe --vue "cvc hebdo" » (aussi --vue=... ou --vue"..." collé) ; sinon nom de l'exe
        string[] parts;
        var arg = args?.FirstOrDefault(a => a.StartsWith("--vue", StringComparison.OrdinalIgnoreCase));
        if (arg is not null)
        {
            var value = arg[5..].TrimStart('=', ':');
            if (value.Length == 0 && args!.ToList().IndexOf(arg) is var i && i + 1 < args!.Count) value = args[i + 1];
            parts = value.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries).Prepend("relevpro").ToArray();
        }
        else
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(exePath ?? "") ?? "";
            parts = name.Split('_', StringSplitOptions.RemoveEmptyEntries);
        }
        if (parts.Length < 2 || Norm(parts[0]) != "relevpro") return;
        Recurrence? rec = null; var words = new List<string>(); Site? site = null;
        foreach (var p in parts.Skip(1))
        {
            var n = Norm(p);
            if (n.StartsWith("hebdo")) rec = Recurrence.Hebdo;
            else if (n.StartsWith("mensuel")) rec = Recurrence.Mensuel;
            else if (n.StartsWith("trimestriel")) rec = Recurrence.Trimestriel;
            else if (n.StartsWith("semestriel")) rec = Recurrence.Semestriel;
            else if (n.StartsWith("annuel")) rec = Recurrence.Annuel;
            else if (App.Sites.FirstOrDefault(x => Norm(x.Nom) == n) is { } st) site = st; // un mot qui est le nom d'un site : ouvre ce site
            else words.Add(n);
        }
        if (site is not null && site.Id != App.CurrentSite.Id)
        {
            App.SwitchSite(site.Id); // le modèle de vue principal est remplacé : la vue s'ouvre dans le nouveau
            (System.Windows.Application.Current.MainWindow?.DataContext as MainViewModel)?.OpenViewMatching(rec, string.Concat(words));
            return;
        }
        OpenViewMatching(rec, string.Concat(words));
    }

    /// <summary>Ouvre la vue du site actif dont « famille + nom » ou « nom » correspond à <paramref name="key"/> (récurrence facultative).</summary>
    private void OpenViewMatching(Recurrence? rec, string key)
    {
        var views = App.Db.ReadingViews.AsNoTracking().ToList().Where(v => rec is null || v.Recurrence == rec).ToList();
        string[] Names(ReadingView v) => new[] { Norm(v.Nom), Norm(v.Famille + v.Nom), Norm(v.Nom + v.Famille) };
        var view = views.FirstOrDefault(v => Names(v).Contains(key)) ?? views.FirstOrDefault(v => key.Length > 0 && Names(v).Any(n => n.Contains(key)));
        if (view is not null) OpenView(view.Id);
    }

    private static string Norm(string s) =>
        new string(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant();

    /// <summary>Ouvre une vue ; avec <paramref name="date"/>, la saisie s'ouvre sur la période de cette date.</summary>
    public void OpenView(int viewId, DateTime? date = null)
    {
        var item = ViewItems().FirstOrDefault(c => c.ViewId == viewId);
        if (item is null) return;
        SelectedItem = item;
        if (date is { } dt && CurrentViewModel is ViewModels.Releves.ReadingViewModel vm) vm.RefDate = dt;
    }

    partial void OnSelectedItemChanged(NavigationItem? value)
    {
        // Sélectionner le menu « Relevés » le déplie aussi.
        if (value == _viewsMenu) _viewsMenu.IsExpanded = true;

        foreach (var item in NavigationItems) item.IsSelected = item == value;
        foreach (var child in _viewsMenu.Children) { child.IsSelected = child == value; foreach (var leaf in child.Children) leaf.IsSelected = leaf == value; }
        HelpItem.IsSelected = value == HelpItem;
        SettingsItem.IsSelected = value == SettingsItem;
        NotificationsItem.IsSelected = value == NotificationsItem;

        // Serveur de base de données : d'autres postes écrivent en même temps. On oublie les lignes déjà lues
        // (rien n'est en attente, les saisies sont enregistrées tout de suite) pour relire le serveur.
        if (App.DbFactory.IsServer && !App.Db.ChangeTracker.HasChanges()) App.Db.ChangeTracker.Clear();

        value?.Reset(); // écran reconstruit à chaque sélection : données toujours à jour (relevés saisis dans une autre vue, autre poste)
        CurrentViewModel = value?.GetOrCreateViewModel();
        RefreshNotificationBadge();
    }

    [RelayCommand] private void ShowHelp() => SelectedItem = HelpItem;
    [RelayCommand] private void ShowSettings() => SelectedItem = SettingsItem;
    [RelayCommand] private void ShowNotificationsPage() => ShowNotifications();
}
