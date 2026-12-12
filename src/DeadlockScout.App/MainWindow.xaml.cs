using System.Windows;
using System.Windows.Controls;
using ListBox = System.Windows.Controls.ListBox;
using DeadlockScout.App.Services;
using DeadlockScout.App.ViewModels;

namespace DeadlockScout.App;

/// <summary>The main window's pages (2.0); Diagnostics is a tab of Settings.</summary>
public enum AppPage { Home, Games, Heroes, Settings, Diagnostics }

/// <summary>
/// The app's one window (2.0): Home, Games, Heroes and Settings in the sidebar, the overlay's switches at its foot.
/// A view only: what its buttons do lives in <see cref="AppShell"/>, which builds this window when it is opened and lets
/// it go when it is closed to the tray, so a closed window holds no memory through a match. The pages other than Home
/// are built when first shown and kept while the window is open.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppShell _shell;
    private FrameworkElement? _games, _heroes, _settingsHost;
    private ListBox? _settingsTabs;
    private ContentControl? _settingsContent;
    private FrameworkElement? _settings, _diagnostics;

    public MainWindow(AppShell shell, OverlayState state)
    {
        InitializeComponent();
        _shell = shell;
        DataContext = state;
        ShowPreview(shell.PreviewOn);
        // Home's third tile: the game score once there are scores (2.0), else the pace against the gate.
        void Third() => ThirdTile.Content = state.HasScores ? state.ScoreTile : state.PaceTile;
        Third();
        Action onScores = () => Dispatcher.BeginInvoke(Third);
        state.ScoresChanged += onScores;
        Closed += (_, _) => state.ScoresChanged -= onScores;
        shell.PreviewChanged += ShowPreview;
        Closed += (_, _) => shell.PreviewChanged -= ShowPreview; // the shell outlives this window
    }

    /// <summary>The page on screen.</summary>
    public AppPage Page { get; private set; } = AppPage.Home;

    /// <summary>Shows <paramref name="page"/>, building it the first time.</summary>
    public void ShowPage(AppPage page)
    {
        Page = page;
        var (title, subtitle) = page switch
        {
            AppPage.Games => ("Games", "Your games, and each one against your rank gate"),
            AppPage.Heroes => ("Heroes", "The heroes you play"),
            AppPage.Settings or AppPage.Diagnostics => ("Settings", "Every option applies at once; Diagnostics for when something is off"),
            _ => ("Home", "Today, your last match and the live one"),
        };
        PageTitleText.Text = title;
        PageSubtitleText.Text = subtitle;
        foreach (var (button, on) in new[] { (NavHome, page == AppPage.Home), (NavGames, page == AppPage.Games), (NavHeroes, page == AppPage.Heroes),
                                             (NavSettings, page is AppPage.Settings or AppPage.Diagnostics) })
            button.Uid = on ? "current" : "";

        if (page == AppPage.Home)
        {
            PageHost.Content = null;
            PageHost.Visibility = Visibility.Collapsed;
            BodyScroll.Visibility = Visibility.Visible;
            return;
        }
        PageHost.Content = page switch
        {
            AppPage.Games => _games ??= _shell.CreateGamesPage(),
            AppPage.Heroes => _heroes ??= _shell.CreateHeroesPage(),
            _ => SettingsHost(page == AppPage.Diagnostics),
        };
        BodyScroll.Visibility = Visibility.Collapsed;
        PageHost.Visibility = Visibility.Visible;
    }

    /// <summary>Opens Games on one game.</summary>
    public void OpenGame(long matchId)
    {
        ShowPage(AppPage.Games);
        (_games as History.GamesPage)?.OpenGame(matchId);
    }

    /// <summary>Settings with its two tabs, Settings and Diagnostics; <paramref name="diagnostics"/> picks the second.</summary>
    private FrameworkElement SettingsHost(bool diagnostics)
    {
        if (_settingsHost is null)
        {
            _settingsTabs = new ListBox { Style = (Style)FindResource("TabStrip"), Margin = new Thickness(0, 0, 8, 10) };
            _settingsTabs.Items.Add(new TabItemText("Settings"));
            _settingsTabs.Items.Add(new TabItemText("Diagnostics"));
            _settingsContent = new ContentControl { Focusable = false };
            _settingsTabs.SelectionChanged += (_, _) => _settingsContent.Content = _settingsTabs.SelectedIndex == 1
                ? _diagnostics ??= _shell.CreateDiagnosticsPage()
                : _settings ??= _shell.CreateSettingsPage();
            var dock = new DockPanel();
            DockPanel.SetDock(_settingsTabs, Dock.Top);
            dock.Children.Add(_settingsTabs);
            dock.Children.Add(_settingsContent);
            _settingsHost = dock;
        }
        _settingsTabs!.SelectedIndex = diagnostics ? 1 : 0;
        return _settingsHost;
    }

    /// <summary>A tab's label, for the tab strip's template (it binds Text).</summary>
    private sealed record TabItemText(string Text);

    private void ShowPreview(bool on) => PreviewButton.Content = on ? "Stop preview" : "Preview overlay";

    private void ExitApp(object sender, RoutedEventArgs e) => _shell.Exit();
    private void ToggleOverlay(object sender, RoutedEventArgs e) => _shell.ToggleOverlay();
    private void PreviewOverlay(object sender, RoutedEventArgs e) => _shell.TogglePreview();
    private void AddCondebug(object sender, RoutedEventArgs e) => _shell.AddCondebug();
    private void ShowDemo(object sender, RoutedEventArgs e) => _shell.ToggleDemo();
    private void ShowHome(object sender, RoutedEventArgs e) { ShowPage(AppPage.Home); BodyScroll.ScrollToTop(); }
    private void ShowGames(object sender, RoutedEventArgs e) => ShowPage(AppPage.Games);
    private void ShowHeroes(object sender, RoutedEventArgs e) => ShowPage(AppPage.Heroes);
    private void ShowSettings(object sender, RoutedEventArgs e) => ShowPage(AppPage.Settings);
    private void OpenRecentGame(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long matchId }) _shell.OpenGame(matchId);
    }

    private void OpenBestGame(object sender, RoutedEventArgs e)
    {
        if (DataContext is OverlayState { Monthly.BestMatchId: > 0 and var id }) _shell.OpenGame(id);
    }

    /// <summary>The monthly recap's card on the clipboard (2.0); the button says for a moment whether it worked.</summary>
    private async void CopyRecapCard(object sender, RoutedEventArgs e)
    {
        bool ok = DataContext is OverlayState s && Services.ShareCard.Copy(s.Monthly);
        RecapShareButton.Content = ok ? "Copied" : "Could not copy";
        await Task.Delay(TimeSpan.FromSeconds(2));
        RecapShareButton.Content = "Copy as image";
    }

    /// <summary>The last match's share card on the clipboard; the button says for a moment whether it worked.</summary>
    private async void CopyShareCard(object sender, RoutedEventArgs e)
    {
        bool ok = DataContext is OverlayState s && Services.ShareCard.Copy(s.LastMatch);
        ShareButton.Content = ok ? "Copied" : "Could not copy";
        await Task.Delay(TimeSpan.FromSeconds(2));
        ShareButton.Content = "Copy as image";
    }
}
