using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DeadlockScout.App.Services;
using DeadlockScout.App.ViewModels;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Builds;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Session;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;

namespace DeadlockScout.App.History;

/// <summary>
/// Your recent games: a summary row (rank over 30 days, win rate, KDA, main heroes, last 15 results) and a card per
/// game. Clicking a card opens its soul timeline, with each item bought marked on it, and the purchases in order. The
/// timeline can carry a rank gate: the average souls of a chosen rank on the game's hero, the tier above yours to start.
/// </summary>
public partial class GamesPage : System.Windows.Controls.UserControl
{
    private bool _loadedOnce;
    public const int GameCount = 20;

    private readonly MatchHistoryService? _service;
    /// <summary>Sends replay salts from Steam's cache to deadlock-api now; returns what to tell the player.</summary>
    private readonly Func<CancellationToken, Task<string>>? _sendMatches;
    private readonly AssetCatalog _assets;
    private readonly ItemIcons? _icons;
    private readonly uint _me;
    private readonly MatchHistoryViewModel _vm = new();
    private readonly DispatcherTimer _iconTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _iconTicks;
    private readonly Func<int, int, CancellationToken, Task<PaceCurve?>>? _goalCurves;
    private readonly GoalSettings _goal;
    private readonly Action<bool>? _saveLowRanks;
    private readonly Dictionary<(int Hero, int Tier), PaceCurve?> _goalCache = new();
    private readonly Func<int, int, CancellationToken, Task<IReadOnlyDictionary<long, ItemTiming>>>? _itemTimings;
    private readonly Dictionary<(int Hero, int Tier), IReadOnlyDictionary<long, ItemTiming>?> _timingCache = new();
    private readonly Func<int, int, CancellationToken, Task<IReadOnlyList<CounterItem>>>? _counterItems;
    private readonly Dictionary<(int Mine, int Enemy), Task<IReadOnlyList<CounterItem>?>> _counterCache = new();
    private readonly Func<int, int, CancellationToken, Task<SourceRates?>>? _sourceRates;
    private readonly Func<int, int, CancellationToken, Task<FightRates?>>? _fightRates;
    private readonly Func<int, int, CancellationToken, Task<LaneRates?>>? _at10Rates;
    private readonly Func<int, int, CancellationToken, Task<IReadOnlyList<AbilityOrderStat>>>? _abilityOrders;
    private readonly Func<NextFocus?> _nextFocus;
    private readonly Func<(string Pool, string Friends)>? _pool;
    private readonly Dictionary<(int Hero, int Tier), IReadOnlyList<AbilityOrderStat>?> _abilityCache = new();
    private readonly Dictionary<(int Hero, int Tier), LaneRates?> _at10Cache = new();
    private readonly Dictionary<(int Hero, int Tier), FightRates?> _fightCache = new();
    private readonly Action<TargetSettings>? _saveTargets;
    private readonly Action<int, string?>? _saveNote;
    private readonly Func<long, CancellationToken, Task>? _addMatch;
    private readonly Action<int, IReadOnlyList<long>?>? _savePlan;
    private IReadOnlyDictionary<int, List<long>> _plans;
    private readonly Func<int, int, CancellationToken, Task<IReadOnlyList<ItemBucketStat>>>? _itemStats;
    private readonly Dictionary<(int Hero, int Tier), IReadOnlyList<ItemBucketStat>?> _statCache = new();
    private IReadOnlyDictionary<int, string> _notes;
    private bool _pickingNote;
    private readonly Dictionary<(int Hero, int Tier), SourceRates?> _sourceCache = new();
    private int? _myBadge;
    private int _goalVersion;

    /// <param name="goalCurves">A rank tier's average curve on a hero (hero id, tier); null leaves the timelines without a gate.</param>
    /// <param name="saveLowRanks">Writes the Initiate and Seeker choice to settings, so the overlay's goal follows it.</param>
    /// <param name="itemTimings">A rank tier's average buy time of each item on a hero (hero id, tier), for the item timings.</param>
    /// <param name="counterItems">The counter items for your hero against an enemy hero (your hero id, theirs), for the counter notes.</param>
    /// <param name="sourceRates">A rank tier's souls a minute by source on a hero (hero id, tier), for the soul sources.</param>
    /// <param name="fightRates">A rank tier's fight rates on a hero (hero id, tier), for the fight stats (1.1).</param>
    /// <param name="targets">Your targets, checked against every game; <paramref name="saveTargets"/> writes edits back to settings.</param>
    /// <param name="notes">Your matchup notes by hero id; <paramref name="saveNote"/> writes one back to settings (empty removes it).</param>
    public GamesPage(MatchHistoryService? service, AssetCatalog assets, ItemIcons? icons, uint me,
                              Func<int, int, CancellationToken, Task<PaceCurve?>>? goalCurves = null, GoalSettings? goal = null, Action<bool>? saveLowRanks = null,
                              Func<int, int, CancellationToken, Task<IReadOnlyDictionary<long, ItemTiming>>>? itemTimings = null,
                              Func<int, int, CancellationToken, Task<IReadOnlyList<CounterItem>>>? counterItems = null,
                              Func<int, int, CancellationToken, Task<SourceRates?>>? sourceRates = null,
                              TargetSettings? targets = null, Action<TargetSettings>? saveTargets = null,
                              Func<CancellationToken, Task<string>>? sendMatches = null,
                              Func<IReadOnlyList<TeammateRow>>? friends = null,
                              Func<long, IReadOnlyList<TimeSpan>>? marks = null,
                              IReadOnlyDictionary<int, string>? notes = null, Action<int, string?>? saveNote = null,
                              Func<long, CancellationToken, Task>? addMatch = null,
                              Func<int, int, CancellationToken, Task<IReadOnlyList<ItemBucketStat>>>? itemStats = null,
                              IReadOnlyDictionary<int, List<long>>? plans = null, Action<int, IReadOnlyList<long>?>? savePlan = null,
                              Func<int, int, CancellationToken, Task<FightRates?>>? fightRates = null,
                              Func<int, int, CancellationToken, Task<LaneRates?>>? at10Rates = null,
                              Func<int, int, CancellationToken, Task<IReadOnlyList<AbilityOrderStat>>>? abilityOrders = null,
                              Func<NextFocus?>? nextFocus = null, bool heroes = false, Func<(string Pool, string Friends)>? pool = null)
    {
        _pool = pool;
        _nextFocus = nextFocus ?? (() => null);
        _abilityOrders = abilityOrders;
        _at10Rates = at10Rates;
        _fightRates = fightRates;
        _plans = plans ?? new Dictionary<int, List<long>>();
        _savePlan = savePlan;
        _itemStats = itemStats;
        _addMatch = addMatch;
        _vm.Marks = marks ?? (_ => Array.Empty<TimeSpan>());
        _notes = notes ?? new Dictionary<int, string>();
        _saveNote = saveNote;
        _friends = friends ?? (() => Array.Empty<TeammateRow>());
        _sendMatches = sendMatches;
        _counterItems = counterItems;
        _sourceRates = sourceRates;
        _saveTargets = saveTargets;
        InitializeComponent();
        _service = service;
        _assets = assets;
        _icons = icons;
        _me = me;
        _goalCurves = goalCurves;
        _goal = goal ?? new GoalSettings();
        _saveLowRanks = saveLowRanks;
        _itemTimings = itemTimings;
        _vm.IncludeLowRanks = _goal.IncludeLowRanks;
        _vm.SetTargets(targets ?? new TargetSettings());
        _vm.SetFocus(_nextFocus());
        _vm.HeroesMode = heroes;
        _vm.PropertyChanged += OnVmChanged;
        DataContext = _vm;
        _iconTimer.Tick += (_, _) =>
        {
            // Icons load in the background; pick them up for a minute, then stop asking.
            if (!_vm.RefreshIcons(_icons) || ++_iconTicks > 60) _iconTimer.Stop();
        };
        SendButton.Visibility = sendMatches is null ? Visibility.Collapsed : Visibility.Visible;
        AddMatchPanel.Visibility = addMatch is null ? Visibility.Collapsed : Visibility.Visible;
        // A page is loaded each time the main window shows it: the history is read the first time only.
        Loaded += async (_, _) => { if (_loadedOnce) return; _loadedOnce = true; await LoadAsync(); };
        Unloaded += (_, _) => _iconTimer.Stop();
    }

    /// <summary>The header and the scrolling body, for the screenshot renderer.</summary>
    public FrameworkElement HeaderPart => Header;
    public FrameworkElement BodyPart => Body;
    /// <summary>The list and the right side together (2.0), for the screenshots.</summary>
    public FrameworkElement SplitPart => Split;
    /// <summary>The processing reminder at the bottom (0.8), for the screenshot renderer.</summary>
    public FrameworkElement ReminderPart => ProcessingReminder;

    private async Task LoadAsync()
    {
        if (_service is null) return;
        if (_me == 0) { _vm.Status = "No Steam account found; set accountId in settings.json."; return; }
        RefreshButton.IsEnabled = false;
        _vm.Status = "Loading your match history…";
        try
        {
            // The games already cached at once (0.8), then what is new behind them.
            bool shownCached = false;
            if (_fullPage is null && await _service.GetCachedAsync(_me, GameCount, CancellationToken.None) is { Games.Count: > 0 } cached)
            {
                ShowPage(cached);
                shownCached = true;
                _vm.Status = "Showing your saved games · checking for new ones…";
            }
            var page = await _service.GetAsync(_me, GameCount, CancellationToken.None);
            ShowPage(page);
            if (shownCached && _vm.Status.StartsWith("Showing your saved games", StringComparison.Ordinal)) _vm.Status = "";
        }
        catch (Exception ex)
        {
            _vm.Status = $"Match history unavailable: {ex.Message}";
        }
        finally { RefreshButton.IsEnabled = true; }
    }

    private readonly Func<IReadOnlyList<TeammateRow>> _friends;
    private MatchHistoryPage? _fullPage;
    private bool _settingChoices;

    /// <summary>Screenshot mode: picks a moment on the first game's timeline, so the shot shows every player's net worth there.</summary>
    public void PickMoment(TimeSpan at)
    {
        if (_vm.Games.Count > 0) _vm.Games[0].PickedTime = at;
    }

    private long? _openWhenShown;

    /// <summary>Opens one game (from Home's newest games), now if it is on the page, else once the page has loaded.</summary>
    public void OpenGame(long matchId)
    {
        _openWhenShown = matchId;
        OpenPendingGame();
    }

    private void OpenPendingGame()
    {
        if (_openWhenShown is not { } id || _vm.Games.FirstOrDefault(g => g.MatchId == id) is not { } card) return;
        _openWhenShown = null;
        _vm.SelectedGame = card;
        GamesList.ScrollIntoView(card);
        Scroller.ScrollToTop();
    }

    /// <summary>Screenshots: opens the page's first game.</summary>
    public void PickFirstGame()
    {
        if (_vm.Games.Count > 0) _vm.SelectedGame = _vm.Games[0];
    }

    /// <summary>No game picked: every section of the page's games on the right.</summary>
    public void ShowSummary() => _vm.SelectedGame = null;
    /// <summary>Opens the picked game's tab (0 Summary, 1 Laning, 2 Fights, 3 Build), for the screenshots.</summary>
    public void ShowTab(int tab)
    {
        if (_vm.SelectedGame is { } c) c.Tab = tab;
    }


    /// <summary>The picked game as the share card, on the clipboard: your own numbers only.</summary>
    private async void CopyGameCard(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedGame is not { } c || sender is not System.Windows.Controls.Button button) return;
        var card = new PostMatchViewModel
        {
            Title = $"{c.Hero.Name} · {c.ResultText} · {c.DurationText} · {c.KdaLine} · {c.SoulsText} ({c.SpmText})",
            Pace = c.GoalText,
            Lane = c.LaneText,
            Phases = c.PhaseResults.Count == 0 ? "" : "Phases: " + string.Join(" · ", c.PhaseResults.Select(p => $"{Phases.Name(p.Phase).ToLowerInvariant()} {(p.Delta is { } d ? Format.Signed(d) : "–")}")),
            Won = c.ResultText.StartsWith("Vic", StringComparison.OrdinalIgnoreCase) || c.ResultText.StartsWith("Won", StringComparison.OrdinalIgnoreCase),
            HasData = true,
        };
        bool ok = ShareCard.Copy(card);
        button.Content = ok ? "Copied" : "Could not copy";
        await Task.Delay(TimeSpan.FromSeconds(2));
        button.Content = "Copy as image";
    }

    /// <summary>Shows a page: the live one, or the demo for screenshots; the filter bar's choice applies to it.</summary>
    public void ShowPage(MatchHistoryPage page)
    {
        _fullPage = page;
        _settingChoices = true;
        try { _vm.SetFilterChoices(page, _friends(), _assets); }
        finally { _settingChoices = false; }
        Render();
    }

    /// <summary>The filter as the bar shows it.</summary>
    private HistoryFilter CurrentFilter()
    {
        int hero = _vm.HeroFilter?.Value ?? 0, friend = _vm.FriendFilter?.Value ?? 0;
        var with = friend == 0 ? null : _friends().FirstOrDefault(f => (int)f.AccountId == friend)?.MatchIds?.ToHashSet();
        return new HistoryFilter(hero == 0 ? null : hero, _vm.RankedOnly, with, (ModeFilter)(_vm.ModeFilterChoice?.Value ?? 0));
    }

    /// <summary>Lays the page out through the filter: the cards, the summary and every section below are of the kept games.</summary>
    private void Render()
    {
        if (_fullPage is not { } full) return;
        var filter = CurrentFilter();
        var page = filter.Apply(full);
        if (_pool?.Invoke() is { } pool) { _vm.PoolText = pool.Pool; _vm.FriendsText = pool.Friends; }
        long? picked = _vm.SelectedGame?.MatchId;
        _vm.SelectedGame = null;
        _vm.Load(page, _assets, _icons, DateTimeOffset.Now);
        foreach (var c in _vm.Games) c.SetFocus(_vm.Focus);
        if (!filter.IsAll) _vm.GamesTitle = $"Recent games · {page.Games.Count} of {full.Games.Count} shown";
        _vm.RefreshTargets();
        RefreshNotes();
        _vm.SetPlans(_plans, _assets);
        _vm.SetHeroCard(filter.HeroId, full.History ?? full.Games.Select(g => g.Entry).ToList(), page.Games.Select(g => g.Entry).ToList(), _assets);
        _myBadge = page.Rank.Current;
        // Keep a rank picked by hand across a refresh; the first page starts on the tier above yours.
        _vm.SetGoalChoices(_vm.Goal?.Value ?? RankGoal.Resolve(_goal with { IncludeLowRanks = _vm.IncludeLowRanks }, _myBadge));
        _ = ApplyGoalAsync();
        if (_counterItems is not null)
        {
            // Counter items for an opened game load when it is first opened (one cached call per enemy hero); the page's
            // nemeses load now, three calls at most.
            foreach (var card in _vm.Games)
            {
                card.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GameCardViewModel.IsExpanded) && card.IsExpanded) _ = LoadCountersAsync(card); };
                if (card.IsExpanded) _ = LoadCountersAsync(card);
            }
            _vm.SetNemeses(CounterNotes.Nemeses(page.Games), _assets);
            _ = LoadNemesisCountersAsync();
        }
        _iconTicks = 0;
        if (_icons is { Enabled: true }) _iconTimer.Start();
        if (picked is { } id && _openWhenShown is null) _openWhenShown = id; // keep the picked game across a refresh or a filter
        OpenPendingGame();
        // Games opens on the newest game; the Heroes page has no picked game.
        if (!_vm.HeroesMode && _vm.SelectedGame is null && _vm.Games.Count > 0) _vm.SelectedGame = _vm.Games[0];
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// "Send my matches to deadlock-api": the replay salts Steam cached when you opened your matches in Deadlock go to
    /// deadlock-api now, instead of waiting for the next automatic pass or for someone else in the match to send them.
    /// </summary>
    /// <summary>
    /// Writes the games shown (the filter bar applies) to a CSV for a spreadsheet: your own numbers only, with the pace
    /// against the rank gate picked on the cards when it is loaded.
    /// </summary>
    private void ExportCsv(object sender, RoutedEventArgs e)
    {
        if (_vm.Games.Count == 0) { _vm.Status = "No games to export."; return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export the games shown to a spreadsheet",
            FileName = $"deadlockscout-matches-{DateTimeOffset.Now:yyyy-MM-dd}.csv",
            Filter = "CSV for a spreadsheet (*.csv)|*.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string? gate = _vm.Goal?.Text;
        var rows = _vm.Games.Select(c => new CsvGame(c.Entry, c.HeroName, c.GoalDelta, c.GoalDelta is null ? null : gate, Format.Rank(c.Entry.RankedBadge)));
        try
        {
            // With a byte order mark, so Excel reads the hero names' accents right.
            System.IO.File.WriteAllText(dialog.FileName, HistoryCsv.Format(rows, TimeZoneInfo.Local), new System.Text.UTF8Encoding(true));
            _vm.Status = $"Exported {_vm.Games.Count} games to {System.IO.Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _vm.Status = $"Could not export: {ex.Message}";
        }
    }

    private async void SendMatches(object sender, RoutedEventArgs e)
    {
        if (_sendMatches is null) return;
        SendButton.IsEnabled = false;
        _vm.Status = "Looking for your matches in Steam's cache…";
        try { _vm.Status = await _sendMatches(CancellationToken.None); }
        catch (Exception ex) { _vm.Status = $"Could not send: {ex.Message}"; }
        finally { SendButton.IsEnabled = true; }
    }

    /// <summary>A hero's name in the summary opens its page: the filter set to that hero (0.8).</summary>
    private void OpenHero(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HeroUsageViewModel h } && _vm.HeroFilters.FirstOrDefault(o => o.Value == h.HeroId) is { } option)
            _vm.HeroFilter = option;
    }

    /// <summary>Opens a hero's page from code (the screenshots).</summary>
    public void OpenHeroPage(int heroId)
    {
        if (_vm.HeroFilters.FirstOrDefault(o => o.Value == heroId) is { } option) _vm.HeroFilter = option;
    }

    /// <summary>The hero page's way back to every hero.</summary>
    private void AllHeroes(object sender, RoutedEventArgs e) => _vm.HeroFilter = _vm.HeroFilters.FirstOrDefault();

    /// <summary>Sets one hero's build plan (null clears it), saves it to settings and checks the page against it.</summary>
    private void SavePlan(int heroId, IReadOnlyList<long>? items, string done)
    {
        var plans = BuildPlans.With(_plans, heroId, items);
        if (BuildPlans.Same(plans, _plans)) return;
        try { _savePlan?.Invoke(heroId, items); }
        catch (Exception ex) { _vm.Status = $"Could not save settings.json: {ex.Message}"; return; }
        _plans = plans;
        _vm.SetPlans(_plans, _assets);
        _vm.Status = done;
    }

    /// <summary>An opened game's "Use this build as my plan": its big items in the order bought.</summary>
    private void UseAsPlan(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GameCardViewModel card }) return;
        var items = BuildPlans.FromGame(card.Purchases.Select(p => p.Item), _assets.ItemCost);
        if (items.Count == 0) { _vm.Status = "That game has no big item to make a plan from."; return; }
        SavePlan(card.HeroId, items, $"Your {card.HeroName} plan is this game's {items.Count} items; every {card.HeroName} game is checked against it.");
    }

    private void ClearPlan(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PlanRowViewModel row }) SavePlan(row.HeroId, null, $"Your {row.Hero} plan is cleared.");
    }

    /// <summary>A plan typed by hand: item names in order, separated by commas (or semicolons, or lines).</summary>
    private void SaveTypedPlan(object sender, RoutedEventArgs e)
    {
        if (_vm.PlanHero is not { } hero) return;
        var names = _vm.PlanInput.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var shop = _assets.Items.Where(i => i.Slot != "ability" && i.Cost >= BuildReview.MinCost).ToList();
        var items = new List<long>();
        var unknown = new List<string>();
        foreach (var name in names)
        {
            if (shop.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)) is { } item) items.Add(item.Id);
            else unknown.Add(name);
        }
        if (unknown.Count > 0) { _vm.Status = $"Not an item of 1,250 souls or more: {string.Join(", ", unknown)}. Check the spelling; nothing was saved."; return; }
        if (items.Count == 0) { _vm.Status = "Type the items in order, separated by commas."; return; }
        SavePlan(hero.Value, items, $"Your {hero.Text} plan has {BuildPlans.Clean(items).Count} items.");
        _vm.PlanInput = "";
    }

    /// <summary>"Add a match by id" (0.7): reads the id, keeps it as a processing card and asks deadlock-api for it.</summary>
    private async void AddMatch(object sender, RoutedEventArgs e)
    {
        if (_addMatch is null) return;
        if (PastedMatchId.Read(AddMatchBox.Text) is not { } id)
        {
            _vm.Status = "That is not a match id: paste the number from the match's details in Deadlock.";
            return;
        }
        if (_fullPage?.Games.Any(g => g.Entry.MatchId == id) == true)
        {
            _vm.Status = $"Match {id} is already in your history.";
            return;
        }
        AddMatchButton.IsEnabled = false;
        try
        {
            await _addMatch(id, CancellationToken.None);
            AddMatchBox.Text = "";
            await LoadAsync();
            _vm.Status = $"Asked deadlock-api to fetch match {id} from Valve; it shows as processing until it arrives (minutes, or an hour when Valve is slow).";
        }
        catch (Exception ex) { _vm.Status = $"Could not add the match: {ex.Message}"; }
        finally { AddMatchButton.IsEnabled = true; }
    }

    /// <summary>The counter items for each enemy hero of an opened game, marked bought or not in it.</summary>
    private async Task LoadCountersAsync(GameCardViewModel card)
    {
        if (card.CountersRequested || card.Detail is not { } detail) return;
        card.CountersRequested = true;
        var myHero = _assets.HeroName(card.HeroId);
        foreach (var row in card.Counters.ToList())
            row.SetItems(await CountersAsync(card.HeroId, row.EnemyHeroId), _assets, myHero, id => CounterNotes.Bought(detail, id));
    }

    private async Task LoadNemesisCountersAsync()
    {
        foreach (var row in _vm.Nemeses.ToList())
            row.SetItems(await CountersAsync(row.MyHeroId, row.EnemyHeroId), _assets, _assets.HeroName(row.MyHeroId), _ => null);
    }

    /// <summary>One request per hero pair for the window's life (the service caches across windows); null when it failed.</summary>
    private Task<IReadOnlyList<CounterItem>?> CountersAsync(int myHero, int enemyHero)
    {
        if (!_counterCache.TryGetValue((myHero, enemyHero), out var task))
        {
            task = Fetch();
            _counterCache[(myHero, enemyHero)] = task;
        }
        return task;

        async Task<IReadOnlyList<CounterItem>?> Fetch()
        {
            try { return await _counterItems!(myHero, enemyHero, CancellationToken.None); }
            catch (Exception) { _counterCache.Remove((myHero, enemyHero)); return null; }
        }
    }

    /// <summary>The notes card: the hero list and the written notes, keeping the picked hero.</summary>
    private void RefreshNotes()
    {
        _pickingNote = true;
        try { _vm.SetNotes(_notes, _fullPage?.Games.Select(g => g.Entry.HeroId) ?? Enumerable.Empty<int>(), _assets); }
        finally { _pickingNote = false; }
        foreach (var card in _vm.Games) card.SetLaneNotes(_notes, _assets);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MatchHistoryViewModel.Goal)) _ = ApplyGoalAsync();
        else if (e.PropertyName == nameof(MatchHistoryViewModel.NoteHero) && !_pickingNote)
        {
            _pickingNote = true;
            try { _vm.NoteText = _vm.NoteHero is { } h ? MatchupNotes.For(_notes, h.Value) ?? "" : ""; }
            finally { _pickingNote = false; }
        }
        else if (e.PropertyName == nameof(MatchHistoryViewModel.NoteText) && !_pickingNote && _vm.NoteHero is { } hero)
        {
            var notes = MatchupNotes.With(_notes, hero.Value, _vm.NoteText);
            if (MatchupNotes.Same(notes, _notes)) return;
            try { _saveNote?.Invoke(hero.Value, _vm.NoteText); }
            catch (Exception ex) { _vm.Status = $"Could not save settings.json: {ex.Message}"; return; }
            _notes = notes;
            RefreshNotes();
        }
        else if (e.PropertyName is nameof(MatchHistoryViewModel.HeroFilter) or nameof(MatchHistoryViewModel.FriendFilter)
                 or nameof(MatchHistoryViewModel.RankedOnly) or nameof(MatchHistoryViewModel.ModeFilterChoice)) { if (!_settingChoices) Render(); }
        else if (e.PropertyName is nameof(MatchHistoryViewModel.TargetSpmText) or nameof(MatchHistoryViewModel.TargetDeathsText)
                 or nameof(MatchHistoryViewModel.TargetTroopersText)
                 or nameof(MatchHistoryViewModel.TargetPhase))
        {
            var targets = _vm.ReadTargets();
            if (targets == _vm.Targets) return;
            try { _saveTargets?.Invoke(targets); }
            catch (Exception ex) { _vm.Status = $"Could not save settings.json: {ex.Message}"; }
            _vm.SetTargets(targets);
        }
        else if (e.PropertyName == nameof(MatchHistoryViewModel.IncludeLowRanks))
        {
            try { _saveLowRanks?.Invoke(_vm.IncludeLowRanks); }
            catch (Exception ex) { _vm.Status = $"Could not save settings.json: {ex.Message}"; }
            // The same rank stays picked when it is still on the list; a hidden low rank moves up to Acolyte.
            int tier = _vm.Goal?.Value ?? 0;
            _vm.SetGoalChoices(tier == 0 || tier >= RankGoal.Lowest(_vm.IncludeLowRanks) ? tier : RankGoal.Lowest(false));
        }
    }

    /// <summary>
    /// Puts the picked rank's curve on every game's timeline, one curve per hero. The curves come from the analytics
    /// benchmark, which answers every hero of a rank from one cached set of calls, so changing rank costs little.
    /// </summary>
    private async Task ApplyGoalAsync()
    {
        int version = ++_goalVersion;
        int tier = _vm.Goal?.Value ?? 0;
        string rank = tier > 0 && _goalCurves is not null ? RankGoal.Name(tier) : "";
        foreach (var card in _vm.Games.ToList())
        {
            if (rank.Length == 0) { card.SetGoal(null, ""); card.SetItemTimings(null, ""); card.SetSources(null, ""); card.SetFight(null, ""); card.SetAt10(null, ""); card.SetAbilityOrder(null, ""); card.SetBuildReview(null, null, ""); continue; }
            (PaceCurve? Curve, string? Error) goal = (null, null);
            if (card.Souls.Count >= 2)
            {
                if (!_goalCache.ContainsKey((card.HeroId, tier))) card.SetGoalLoading(rank);
                goal = await GoalCurveAsync(card.HeroId, tier);
            }
            var timings = card.Purchases.Count == 0 ? null : await ItemTimingsAsync(card.HeroId, tier);
            var sources = card.Detail?.Sources is null ? null : await SourceRatesAsync(card.HeroId, tier);
            var fight = card.Detail?.Fight is null ? null : await FightRatesAsync(card.HeroId, tier);
            var at10 = card.Detail?.At10 is null ? null : await At10RatesAsync(card.HeroId, tier);
            var orders = card.Detail?.Purchases is not { Count: > 0 } ? null : await AbilityOrdersAsync(card.HeroId, tier);
            var stats = card.Purchases.Count == 0 ? null : await ItemStatsAsync(card.HeroId, tier);
            if (version != _goalVersion) return; // another rank was picked meanwhile
            if (goal.Error is { } error) card.SetGoalError(rank, error);
            else card.SetGoal(card.Souls.Count < 2 ? null : goal.Curve, card.Souls.Count < 2 ? "" : rank);
            card.SetItemTimings(timings, rank);
            card.SetBuildReview(timings, stats, rank);
            card.SetSources(sources, rank);
            card.SetFight(fight, rank);
            card.SetAt10(at10, rank);
            card.SetAbilityOrder(orders, rank);
        }
        _vm.RefreshPhases(rank);
        _vm.RefreshSources(rank);
        _vm.RefreshFight(rank);
        _vm.RefreshAt10(rank);
        _vm.RefreshDeaths(rank);
        _vm.RefreshTargets(); // a phase target is checked against the gate's phases
        _vm.RefreshItemTimings(rank);
        _vm.RefreshBuild(rank);
        if (_icons is { Enabled: true }) { _iconTicks = 0; _iconTimer.Start(); } // the timing rows' item icons
    }

    /// <summary>The rank's ability orders on the hero: the build hint's cached table.</summary>
    private async Task<IReadOnlyList<AbilityOrderStat>?> AbilityOrdersAsync(int heroId, int tier)
    {
        if (_abilityOrders is null) return null;
        if (_abilityCache.TryGetValue((heroId, tier), out var cached)) return cached;
        IReadOnlyList<AbilityOrderStat>? orders = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            orders = await _abilityOrders(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no table for this hero and rank: no ability line
        _abilityCache[(heroId, tier)] = orders;
        return orders;
    }

    /// <summary>The rank's troopers killed and denies by 10:00 on the hero: from the same cached sample as the soul sources.</summary>
    private async Task<LaneRates?> At10RatesAsync(int heroId, int tier)
    {
        if (_at10Rates is null) return null;
        if (_at10Cache.TryGetValue((heroId, tier), out var cached)) return cached;
        LaneRates? rates = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            rates = await _at10Rates(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no sample for this hero and rank: no 10:00 chips
        _at10Cache[(heroId, tier)] = rates;
        return rates;
    }

    /// <summary>The rank's fight rates on the hero: from the same cached sample as the soul sources.</summary>
    private async Task<FightRates?> FightRatesAsync(int heroId, int tier)
    {
        if (_fightRates is null) return null;
        if (_fightCache.TryGetValue((heroId, tier), out var cached)) return cached;
        FightRates? rates = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            rates = await _fightRates(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no sample for this hero and rank: the game shows no fight chips
        _fightCache[(heroId, tier)] = rates;
        return rates;
    }

    /// <summary>The rank's souls by source on the hero: one sample call the first time (then cached for the patch).</summary>
    private async Task<SourceRates?> SourceRatesAsync(int heroId, int tier)
    {
        if (_sourceRates is null) return null;
        if (_sourceCache.TryGetValue((heroId, tier), out var cached)) return cached;
        SourceRates? rates = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            rates = await _sourceRates(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no sample for this hero and rank: the game just shows its own sources
        _sourceCache[(heroId, tier)] = rates;
        return rates;
    }

    /// <summary>The rank's item stats on the hero (the build hint's cached table), for the build suggestions' win rates.</summary>
    private async Task<IReadOnlyList<ItemBucketStat>?> ItemStatsAsync(int heroId, int tier)
    {
        if (_itemStats is null) return null;
        if (_statCache.TryGetValue((heroId, tier), out var cached)) return cached;
        IReadOnlyList<ItemBucketStat>? stats = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            stats = await _itemStats(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no stats: the suggestions go without win rates
        _statCache[(heroId, tier)] = stats;
        return stats;
    }

    private async Task<IReadOnlyDictionary<long, ItemTiming>?> ItemTimingsAsync(int heroId, int tier)
    {
        if (_itemTimings is null) return null;
        if (_timingCache.TryGetValue((heroId, tier), out var cached)) return cached;
        IReadOnlyDictionary<long, ItemTiming>? table = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            table = await _itemTimings(heroId, tier, cts.Token);
        }
        catch (Exception) { } // no timings for this hero: its purchases just show their own times
        _timingCache[(heroId, tier)] = table;
        return table;
    }

    /// <summary>
    /// The rank's curve on the hero, kept for the window's life once it has loaded (or the API has none). A failure (a
    /// timeout behind the rate limiter, an API error) is not kept: the card shows why, and picking the rank again retries.
    /// </summary>
    private async Task<(PaceCurve? Curve, string? Error)> GoalCurveAsync(int heroId, int tier)
    {
        if (_goalCache.TryGetValue((heroId, tier), out var cached)) return (cached, null);
        try
        {
            using var cts = new CancellationTokenSource(GoalTimeout);
            var curve = await _goalCurves!(heroId, tier, cts.Token);
            _goalCache[(heroId, tier)] = curve;
            return (curve, null);
        }
        catch (OperationCanceledException) { return (null, $"no answer in {GoalTimeout.TotalSeconds:0} s (the API may be busy)"); }
        catch (Exception ex) { return (null, ex.Message); }
    }

    /// <summary>A rank's curve is 8 analytics calls the first time (then cached for the patch), behind the per-minute limit.</summary>
    private static readonly TimeSpan GoalTimeout = TimeSpan.FromSeconds(90);

    /// <summary>Clicks on the rank picker stay there instead of opening or closing the card around it.</summary>


    /// <summary>
    /// The page the screenshots show: made-up games with real hero and item ids, so names and colours resolve from the
    /// assets (screenshots never show the icons themselves). The first game is opened with its timelines.
    /// </summary>
    /// <summary>
    /// A made-up rank curve for the screenshots: higher tiers earn faster, and the demo Haze game (Emissary) sits a little
    /// above the Oracle line. No network.
    /// </summary>
    public static PaceCurve DemoGoalCurve(int heroId, int tier)
    {
        var points = Enumerable.Range(0, 11).Select(i =>
        {
            int m = i * 5;
            return new PacePoint(m, null, null, null, (int)((380 + 42 * tier) * m + 3.2 * m * m));
        }).ToList();
        return new PaceCurve(heroId, RankGoal.Bracket(tier), "demo", points, 900, "analytics");
    }

    /// <summary>
    /// Made-up souls by source for a demo game: light on troopers against the demo rank, about level elsewhere, varying a
    /// little from game to game.
    /// </summary>
    /// <summary>Made-up troopers killed and denies by 10:00, a little under the demo gate's Oracle on most games.</summary>
    private static LaneCounts DemoAt10(int seed) => new(TrooperKills: 36 + seed * 7 % 9, Denies: 3 + seed * 5 % 5);

    /// <summary>Made-up fight numbers: damage a little under the demo gate's, objective damage over it, accuracy near it.</summary>
    private static FightStats DemoFight(int minutes, int seed)
    {
        double wobble = (seed * 29 % 11 - 5) / 50.0;
        int shots = (int)(minutes * (95 + seed % 7 * 4));
        return new FightStats(PlayerDamage: (int)(minutes * 1060 * (1 + wobble)), ObjectiveDamage: (int)(minutes * 520 * (1 - wobble)),
            DamageTaken: (int)(minutes * 1130 * (1 + wobble / 2)), ShotsHit: (int)(shots * (0.47 + wobble / 3)), ShotsMissed: shots - (int)(shots * (0.47 + wobble / 3)));
    }

    private static SoulSources DemoSources(int netWorth, int seed)
    {
        double wobble = 0.015 * ((seed % 5) - 2);
        int Part(double share) => (int)(netWorth * share);
        return new SoulSources(Kills: Part(0.18 + wobble), Troopers: Part(0.205 - wobble), Denies: Part(0.006), Jungle: Part(0.215),
            Bosses: Part(0.085), Treasure: Part(0.035), LostOnDeath: 150 + seed % 7 * 40);
    }

    /// <summary>Made-up deaths: spread over the game, respawns growing longer as it goes on, as in the real game.</summary>
    private static IReadOnlyList<DeathRecord> DemoDeaths(int deaths, int minutes, int seed)
        => Enumerable.Range(1, deaths).Select(i =>
        {
            double at = minutes * 60.0 * i / (deaths + 1) + (seed * 37 + i * 53) % 90 - 45;
            return new DeathRecord(TimeSpan.FromSeconds(Math.Round(at)), TimeSpan.FromSeconds(Math.Round(8 + at / 45)));
        }).ToList();

    /// <summary>A made-up rank's souls a minute by source, in step with <see cref="DemoGoalCurve"/> over a 30-minute game.</summary>
    public static SourceRates DemoSourceRates(int heroId, int tier)
    {
        double perMinute = 380 + 42 * tier + 3.2 * 30;
        return new SourceRates(heroId, new Dictionary<SoulSource, double>
        {
            [SoulSource.Troopers] = perMinute * 0.25, [SoulSource.Jungle] = perMinute * 0.2, [SoulSource.Kills] = perMinute * 0.17,
            [SoulSource.Objectives] = perMinute * 0.12, [SoulSource.Other] = perMinute * 0.26,
        }, perMinute * 0.04, 40);
    }

    // Haze's abilities (ids from the assets endpoint): Sleep Dagger, Smoke Bomb, Fixation, Bullet Dance.
    private const long Dagger = 2948410412, Smoke = 2414191464, Fixation = 1080948381, Flurry = 731943444;

    /// <summary>The demo's opened game takes its ability points Sleep Dagger first, maxing it before Fixation.</summary>
    private static readonly MatchItem[] DemoAbilityPoints = new[]
        { Dagger, Fixation, Smoke, Flurry, Dagger, Dagger, Fixation, Dagger, Fixation, Fixation, Flurry, Smoke, Flurry, Smoke }
        .Select((id, i) => new MatchItem(id, TimeSpan.FromSeconds(60 + i * 140), null)).ToArray();

    /// <summary>
    /// A made-up rank's ability orders on Haze, for the screenshots: maxing Fixation first wins 54% over most games,
    /// maxing Sleep Dagger first 49%, so the demo game's order gets its line.
    /// </summary>
    public static IReadOnlyList<AbilityOrderStat> DemoAbilityOrders(int heroId, int tier)
    {
        AbilityOrderStat Order(long[] ids, int matches, int wins) => new(ids, ids.Select((_, i) => 60.0 + i * 140).ToList(), matches, wins);
        return new[]
        {
            Order(new[] { Fixation, Dagger, Smoke, Flurry, Fixation, Fixation, Dagger, Fixation, Dagger, Dagger }, 1120, 605),
            Order(new[] { Dagger, Fixation, Smoke, Flurry, Fixation, Fixation, Fixation, Dagger, Dagger, Dagger }, 700, 378),
            Order(new[] { Dagger, Fixation, Smoke, Flurry, Dagger, Dagger, Dagger, Fixation, Fixation, Fixation }, 900, 441),
        };
    }

    /// <summary>A made-up rank's troopers killed and denies by 10:00, for the screenshots.</summary>
    public static LaneRates DemoAt10Rates(int heroId, int tier) => new(heroId, 30 + 1.5 * tier, 4 + 0.3 * tier, 40);

    /// <summary>A made-up rank's fight rates, for the screenshots: higher tiers deal a little more and hit a little more often.</summary>
    public static FightRates DemoFightRates(int heroId, int tier) => new(heroId, new Dictionary<FightStat, double>
    {
        [FightStat.Damage] = 820 + 60 * tier, [FightStat.ObjectiveDamage] = 310 + 25 * tier,
        [FightStat.DamageTaken] = 900 + 40 * tier, [FightStat.Accuracy] = 0.40 + 0.01 * tier,
    }, 40);

    /// <summary>When the demo player usually buys an item (the first card's build times, or a steady pace for the others).</summary>
    private static double DemoBuyMinute(long item, int order) => item switch
    {
        1009965641 => 0.4, 668299740 => 2.8, 4053935515 => 14.2, 3585132399 => 17.0, 865846625 => 23.4,
        _ => 6 + order * 5.5,
    };

    /// <summary>
    /// Made-up rank buy times for the screenshots: the demo build's times nudged earlier for higher tiers, some items more
    /// than others, so the comparison has early and late items. No network.
    /// </summary>
    public static IReadOnlyDictionary<long, ItemTiming> DemoItemTimings(int heroId, int tier)
    {
        long[] items =
        {
            1009965641, 2829638276, 668299740, 3077079169, 1548066885, 2064029594, 876563814, 4053935515, 3585132399, 7409189,
            865846625, 3884003354, 968099481, 754480263, 3577481646, 1235347618,
        };
        double[] minutes = { 0.4, 0.4, 2.6, 5.4, 6.6, 9.0, 12.4, 12.5, 17.8, 18.6, 21.9, 27.0, 6.4, 11.0, 15.8, 22.0 };
        // How many of the rank's games have each item: most of the demo build is common, its last item is rare, and one
        // item the demo build never buys (the 15th) is common, so the build suggestions have a skip, a late item and a rare one.
        int[] matches = { 900, 850, 880, 400, 620, 300, 700, 760, 640, 500, 560, 60, 70, 80, 720, 90 };
        double scale = 1 - 0.03 * (tier - 7);
        return items.Select((id, i) => new ItemTiming(id, matches[i], minutes[i] * 60 * scale)).ToDictionary(t => t.ItemId);
    }

    /// <summary>The usual build of the demo's older Haze games, in buy order; two of them go another way (<see cref="DemoOffPlan"/>).</summary>
    private static readonly long[] DemoHazeHeld = { 1009965641, 668299740, 4053935515, 3585132399, 865846625 };
    private static readonly long[] DemoHazeOther = { 1009965641, 668299740, 7409189, 876563814, 865846625 };
    private static bool DemoOffPlan(long matchId) => matchId is 97 or 92;

    /// <summary>
    /// A made-up Haze plan for the screenshots: the older Haze games' usual build, which two of them leave, so the page
    /// has games on and off the plan. Not saved anywhere.
    /// </summary>
    public static IReadOnlyDictionary<int, List<long>> DemoPlans(Func<long, int> cost)
        => new Dictionary<int, List<long>>
        {
            [13] = BuildPlans.FromGame(DemoHazeHeld.Select((item, i) => new MatchItem(item, TimeSpan.FromMinutes(DemoBuyMinute(item, i)), null)), cost),
        };

    /// <summary>
    /// Made-up item stats for the screenshots: about even, the item the demo build skips winning more and its rare last
    /// item winning less, so the build suggestions show both. No network.
    /// </summary>
    public static IReadOnlyList<ItemBucketStat> DemoItemStats(int heroId, int tier)
        => DemoItemTimings(heroId, tier).Values.Select(t => new ItemBucketStat(t.ItemId, 0, t.Matches * 10,
            (int)(t.Matches * 10 * (t.ItemId switch { 3577481646 => 0.551, 3884003354 => 0.462, _ => 0.5 })), t.AvgBuyTimeSeconds)).ToList();

    /// <summary>
    /// A made-up soul series ending on <paramref name="total"/>: a fair lane, a slow mid game, a strong finish, so the
    /// demo's phases card has a weakest phase to point at. <paramref name="seed"/> varies the shape a little per game.
    /// </summary>
    private static IReadOnlyList<NetWorthPoint> DemoSouls(int total, int minutes, int seed)
    {
        double Rate(double m) => (m < 10 ? 1.0 + 0.04 * (seed % 3) : m < 20 ? 0.78 + 0.03 * (seed % 4) : 1.05) * (1 + m / 60);
        var raw = new List<(double T, double Nw)> { (0, 0) };
        for (int i = 1; i <= minutes * 2; i++) raw.Add((i * 30, raw[^1].Nw + Rate(i / 2.0)));
        double scale = total / raw[^1].Nw;
        return raw.Select(p => new NetWorthPoint(TimeSpan.FromSeconds(p.T), (int)(p.Nw * scale))).ToList();
    }

    /// <summary>
    /// Made-up counter items for the screenshots: real item ids so names and colours resolve, made-up lifts and game counts.
    /// Leech against Paradox is one the demo build bought; several heroes have none, as most do.
    /// </summary>
    public static IReadOnlyList<CounterItem> DemoCounters(int myHero, int enemyHero)
    {
        const long inhibitor = 2037039379, silencer = 3133167885, frenzy = 339443430, healbane = 2603935618, leech = 865846625, spiritResilience = 2163598980;
        (long Item, double Lift, int Games)[] items = enemyHero switch
        {
            2 => new[] { (inhibitor, 0.013, 44180), (silencer, 0.006, 133722) },
            10 => new[] { (leech, 0.017, 21400) },
            12 => new[] { (healbane, 0.021, 9120) },
            20 => new[] { (frenzy, 0.033, 5737), (spiritResilience, 0.009, 18210) },
            18 => new[] { (healbane, 0.015, 7400) },
            _ => Array.Empty<(long, double, int)>(),
        };
        return items.Select(i => new CounterItem(i.Item, enemyHero, i.Lift, 4.0, i.Games)).ToList();
    }

    public static MatchHistoryPage DemoPage(DateTimeOffset now)
    {
        const uint me = 1000;
        // Haze's build in buy order: (item, minute bought, minute sold or 0).
        (long Id, double At, double Sold)[] build =
        {
            (1009965641, 0.4, 0), (2829638276, 0.4, 19.5), (668299740, 2.8, 0), (3077079169, 5.1, 0), (1548066885, 7.0, 0),
            (2064029594, 9.3, 0), (876563814, 11.6, 0), (4053935515, 14.2, 0), (3585132399, 17.0, 0), (7409189, 19.5, 0),
            (865846625, 23.4, 0), (3884003354, 28.8, 0),
        };
        var duration = new TimeSpan(0, 34, 12);
        var souls = Enumerable.Range(0, (int)duration.TotalSeconds / 30 + 1).Select(i =>
        {
            double t = i * 30;
            // A strong lane, a slower stretch around 15 minutes after a lost fight, then a late surge.
            double nw = 410 * t / 60 + 0.11 * Math.Pow(t / 60, 2) * 60 - 900 * Math.Exp(-Math.Pow((t / 60 - 16) / 3, 2)) + 40 * Math.Sin(t / 70);
            return new NetWorthPoint(TimeSpan.FromSeconds(t), (int)Math.Max(0, nw));
        }).ToList();
        double scale = 31240.0 / souls[^1].NetWorth; // end on the card's 31.2k
        souls = souls.Select(p => p with { NetWorth = (int)(p.NetWorth * scale) }).ToList();

        // Every player's series (for "net worth at any moment"): the demo curve's shape, ending on each one's own souls.
        // The enemy team surges in mid game (a won fight around 16:00) and fades back by the end, so the team graph shows a
        // swing; the end totals are unchanged.
        static double Surge(TimeSpan t) => 1 + 0.16 * Math.Exp(-Math.Pow((t.TotalMinutes - 16) / 4.0, 2));
        // Lanes 1, 4 and 6 with two players a side; you share lane 1 with Abrams against Lady Geist and Paradox.
        HistoryPlayer P(uint id, int hero, int k, int d, int a, int nw, int lane, bool enemy = false) => new(id, hero, k, d, a, nw, id == me,
            souls.Select(p => p with { NetWorth = (int)(p.NetWorth * (nw / 31240.0) * (enemy ? Surge(p.GameTime) : 1)) }).ToList(), lane);
        var team = new[] { P(1001, 1, 9, 5, 12, 33100, 4), P(me, 13, 8, 3, 11, 31240, 1), P(1002, 6, 3, 6, 15, 26400, 1), P(1003, 7, 6, 4, 9, 25800, 6),
                           P(1004, 11, 4, 7, 14, 23100, 4), P(1005, 19, 2, 5, 18, 20900, 6) };
        var enemies = new[] { P(1006, 2, 7, 6, 6, 30400, 4, true), P(1007, 3, 5, 7, 8, 27900, 6, true), P(1008, 4, 6, 5, 7, 26100, 1, true),
                              P(1009, 10, 4, 8, 6, 24300, 1, true), P(1010, 12, 3, 6, 10, 22000, 4, true), P(1011, 14, 1, 6, 9, 19800, 6, true) };
        var first = new MatchDetail(1, 182, 14, 31, build.Where(b => b.Sold == 0).Select(b => b.Id).ToList(), 2, 6, 74, team, enemies, souls,
            build.Select(b => new MatchItem(b.Id, TimeSpan.FromMinutes(b.At), b.Sold > 0 ? TimeSpan.FromMinutes(b.Sold) : null))
                .Concat(DemoAbilityPoints).OrderBy(p => p.BoughtAt).ToList(),
            DemoSources(31240, 1), DemoDeaths(3, 34, 1), DemoFight(34, 1), DemoAt10(1));

        // The rest: (hero, won, k, d, a, souls, minutes, hours ago, badge after).
        (int Hero, bool Won, int K, int D, int A, int Nw, int Min, double Ago, int Badge)[] rest =
        {
            (13, false, 5, 7, 8, 24100, 31, 1.4, 73), (1, true, 11, 2, 9, 29800, 28, 2.1, 74), (13, true, 9, 1, 6, 27300, 27, 26, 73),
            (13, false, 4, 6, 10, 21800, 33, 27, 72), (7, true, 7, 4, 13, 26500, 30, 29, 73), (13, true, 10, 3, 7, 30100, 32, 50, 72),
            (1, false, 6, 8, 5, 22400, 36, 52, 71), (13, true, 8, 4, 12, 28700, 29, 75, 72), (13, true, 12, 5, 4, 32600, 35, 98, 71),
        };
        var games = new List<HistoryGame>
        {
            new(new MatchHistoryEntry(100, 13, now.AddMinutes(-34 - 45), duration, Teams.Amber, 8, 3, 11, 31240, 1, 74, null, Teams.Amber), first),
        };
        long id = 99;
        foreach (var r in rest)
        {
            var start = now.AddHours(-r.Ago).AddMinutes(-r.Min);
            var entry = new MatchHistoryEntry(id--, r.Hero, start, TimeSpan.FromMinutes(r.Min), Teams.Sapphire, r.K, r.D, r.A, r.Nw, r.Won ? 1 : 2, r.Badge, null,
                r.Won ? Teams.Sapphire : Teams.Amber);
            var held = r.Hero == 13 ? (DemoOffPlan(entry.MatchId) ? DemoHazeOther : DemoHazeHeld) : new long[] { 968099481, 754480263, 3577481646, 1235347618 };
            // The held items in buy order, a little later or earlier each game, so the timings card has a spread.
            double drift = 1 + 0.04 * ((int)(id % 5) - 1);
            var bought = held.Select((item, i) => new MatchItem(item, TimeSpan.FromMinutes(Math.Min(r.Min - 1, DemoBuyMinute(item, i) * drift)), null)).ToList();
            // Ivy was in every game lost (and Mo & Krill in some), so the page has heroes that beat you.
            var lineup = r.Won ? enemies : enemies.Select(p => p.HeroId == 14 ? p with { HeroId = 20 } : p.HeroId == 12 && id % 2 == 0 ? p with { HeroId = 18 } : p).ToArray();
            games.Add(new HistoryGame(entry, new MatchDetail(entry.MatchId, 150 + r.K * 4, 9, 29, held, 1 + (int)(id % 4), 6, r.Badge, team, lineup,
                DemoSouls(r.Nw, r.Min, (int)id), bought, DemoSources(r.Nw, (int)id), DemoDeaths(r.D, r.Min, (int)id), DemoFight(r.Min, (int)id), DemoAt10((int)id))));
        }
        var entries = games.Select(g => g.Entry).ToList();

        // Older games for the trends, only as history rows (no cards): a slow climb in souls per minute and a win rate
        // that starts near even. Fixed numbers, no randomness, so the screenshot is the same every time.
        var history = entries.ToList();
        int[] heroes = { 13, 13, 1, 13, 7, 13, 1, 13, 6, 13 };
        for (int i = 0; i < 40; i++)
        {
            int hero = heroes[i % heroes.Length];
            int min = 27 + (i * 7) % 11;
            double spm = 820 - i * 6 + (i * 37 % 13 - 6) * 14; // newer games (low i) earn more
            bool won = (i * 5 + i / 3) % 9 < (i < 20 ? 5 : 4);
            int k = 3 + (i * 3) % 9, d = 2 + (i * 5) % 7, a = 4 + (i * 7) % 11;
            var start = now.AddHours(-120 - i * 9.5).AddMinutes(-min);
            history.Add(new MatchHistoryEntry(id--, hero, start, TimeSpan.FromMinutes(min), Teams.Sapphire, k, d, a, (int)(spm * min), won ? 1 : 2, 71 - i / 10, null,
                won ? Teams.Sapphire : Teams.Amber));
        }
        // The game that just ended, which the API has not stored yet: a processing card above the rest.
        var processing = new[] { new PlayedMatch(101, now.AddMinutes(-39), now.AddMinutes(-3), 13) };
        return new MatchHistoryPage(HistoryMath.Summarize(entries), HistoryMath.Rank(entries, now - MatchHistoryService.RankWindow), games, history, processing);
    }
}
