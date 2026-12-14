using System.Collections.ObjectModel;
using System.Windows.Media;
using DeadlockScout.App.Controls;
using DeadlockScout.App.Services;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Builds;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace DeadlockScout.App.ViewModels;

/// <summary>
/// The match history window: a summary row over your recent games and one card per game, each with a soul timeline
/// and its item purchases. Built from a <see cref="MatchHistoryPage"/>; everything shown is derived here, nothing stored.
/// </summary>
public sealed class MatchHistoryViewModel : ObservableObject
{
    private static Brush WinBrush => Themes.Palette.Good;
    private static Brush LossBrush => Themes.Palette.Bad;
    private static readonly Brush NeutralBrush = Frozen(Color.FromRgb(0x5A, 0x63, 0x70));

    private string _status = "Loading your match history…";
    private bool _hasData;
    private string _rank = "–", _rankLine = "", _winRate = "–", _record = "", _kda = "–", _kdaLine = "", _gamesTitle = "Recent games";
    private PointCollection _rankPoints = new();

    public string Status { get => _status; set => Set(ref _status, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
    /// <summary>"Emissary 3".</summary>
    public string Rank { get => _rank; set => Set(ref _rank, value); }
    /// <summary>"peak Emissary 5 · +2 in 30 days".</summary>
    public string RankLine { get => _rankLine; set => Set(ref _rankLine, value); }
    /// <summary>The rank over the last 30 days, scaled to the 160×36 box beside it.</summary>
    public PointCollection RankPoints { get => _rankPoints; set => Set(ref _rankPoints, value); }
    public string WinRate { get => _winRate; set => Set(ref _winRate, value); }
    /// <summary>"12W 8L · 20 games".</summary>
    public string Record { get => _record; set => Set(ref _record, value); }
    public string Kda { get => _kda; set => Set(ref _kda, value); }
    /// <summary>"10.9 / 5.0 / 6.9 per game".</summary>
    public string KdaLine { get => _kdaLine; set => Set(ref _kdaLine, value); }
    public string GamesTitle { get => _gamesTitle; set => Set(ref _gamesTitle, value); }
    public ObservableCollection<HeroUsageViewModel> MainHeroes { get; } = new();
    /// <summary>Lanes won and lost per hero over the page (0.7).</summary>
    public ObservableCollection<HeroUsageViewModel> LaneRows { get; } = new();
    private string _focusGoal = "", _focusWhy = "";
    /// <summary>The next game's focus (1.1), as the main window shows it; empty when nothing stands out.</summary>
    public string FocusGoal { get => _focusGoal; private set { Set(ref _focusGoal, value); Raise(nameof(HasFocus)); } }
    public string FocusWhy { get => _focusWhy; private set => Set(ref _focusWhy, value); }
    public bool HasFocus => FocusGoal.Length > 0;

    public void SetFocus(NextFocus? focus)
    {
        _focus = focus;
        FocusGoal = focus is null ? "" : char.ToUpperInvariant(focus.Goal[0]) + focus.Goal[1..];
        FocusWhy = focus?.Why ?? "";
        foreach (var g in Games) g.SetFocus(focus);
    }
    private NextFocus? _focus;
    /// <summary>The focus the games are checked against, for cards loaded after it was set.</summary>
    public NextFocus? Focus => _focus;

    private GameCardViewModel? _selectedGame;
    /// <summary>The game open on the right of Games (2.0); null shows every section of the page's games.</summary>
    public GameCardViewModel? SelectedGame
    {
        get => _selectedGame;
        set
        {
            if (ReferenceEquals(_selectedGame, value)) return;
            if (_selectedGame is { } old) old.IsExpanded = false;
            Set(ref _selectedGame, value);
            if (value is not null) value.IsExpanded = true; // its timelines and counter items load as before
            Raise(nameof(HasSelectedGame));
            RaiseModes();
        }
    }
    public bool HasSelectedGame => _selectedGame is not null;

    private string _poolText = "", _friendsText = "";
    /// <summary>Your hero pool against the meta at your rank (the Heroes page), from the session view.</summary>
    public string PoolText { get => _poolText; set { Set(ref _poolText, value); Raise(nameof(HasPool)); } }
    /// <summary>How you do with the friends you queue with (the Heroes page).</summary>
    public string FriendsText { get => _friendsText; set => Set(ref _friendsText, value); }
    public bool HasPool => _heroesMode && (_poolText.Length > 0 || _friendsText.Length > 0);

    private bool _heroesMode;
    /// <summary>
    /// The Heroes page (2.0): the same history, with your heroes listed on the left instead of your games and every
    /// section of the picked hero's games (or all of them) on the right.
    /// </summary>
    public bool HeroesMode { get => _heroesMode; set { Set(ref _heroesMode, value); RaiseModes(); } }
    public bool GamesMode => !_heroesMode;
    /// <summary>Games: the picked game on the right.</summary>
    public bool ShowGameDetail => !_heroesMode && _selectedGame is not null;
    /// <summary>Games with no game yet (an empty page): a hint instead.</summary>
    public bool ShowPickHint => !_heroesMode && _selectedGame is null;
    private void RaiseModes()
    {
        Raise(nameof(GamesMode)); Raise(nameof(ShowGameDetail)); Raise(nameof(ShowPickHint)); Raise(nameof(HasPool));
    }
    private bool _hasLaneRows;
    private string _laneTitle = "";
    public bool HasLaneRows { get => _hasLaneRows; private set => Set(ref _hasLaneRows, value); }
    public string LaneTitle { get => _laneTitle; private set => Set(ref _laneTitle, value); }
    /// <summary>The last 15 results, newest first, as coloured bars.</summary>
    public ObservableCollection<Brush> LastResults { get; } = new();
    public ObservableCollection<GameCardViewModel> Games { get; } = new();
    /// <summary>Matches you played that the API has not stored yet, above the games; none of the numbers count them.</summary>
    public ObservableCollection<ProcessingCardViewModel> Processing { get; } = new();
    private string _processingText = "", _processingTip = "";
    /// <summary>"2 matches processing · deadlock-api has not stored them yet", for the reminder at the bottom (0.8).</summary>
    public string ProcessingText { get => _processingText; private set => Set(ref _processingText, value); }
    public string ProcessingTip { get => _processingTip; private set => Set(ref _processingTip, value); }
    public bool HasProcessing => Processing.Count > 0;
    public TrendsViewModel Trends { get; } = new();
    /// <summary>The marks made with the mark hotkey for a match id (0.6); none by default.</summary>
    public Func<long, IReadOnlyList<TimeSpan>> Marks { get; set; } = _ => Array.Empty<TimeSpan>();

    // The filter bar: one hero, ranked only, or the games with one friend. Value 0 = all.
    public ObservableCollection<TrendOption> HeroFilters { get; } = new();
    public ObservableCollection<TrendOption> FriendFilters { get; } = new();
    public TrendOption? HeroFilter { get => _heroFilter; set => Set(ref _heroFilter, value); }
    public TrendOption? FriendFilter { get => _friendFilter; set => Set(ref _friendFilter, value); }
    public bool RankedOnly { get => _rankedOnly; set => Set(ref _rankedOnly, value); }
    /// <summary>Standard games (the default), Street Brawl, or both (1.0.7); Value is the <see cref="ModeFilter"/>.</summary>
    public ObservableCollection<TrendOption> ModeFilters { get; } = new()
    {
        new TrendOption("Standard games", (int)ModeFilter.Standard),
        new TrendOption("Street Brawl", (int)ModeFilter.StreetBrawl),
        new TrendOption("All modes", (int)ModeFilter.All),
    };
    private TrendOption? _modeFilter;
    public TrendOption? ModeFilterChoice { get => _modeFilter ??= ModeFilters[0]; set => Set(ref _modeFilter, value); }
    public bool HasFriendFilters { get => _hasFriendFilters; private set => Set(ref _hasFriendFilters, value); }
    private TrendOption? _heroFilter, _friendFilter;
    private bool _rankedOnly, _hasFriendFilters;

    /// <summary>
    /// Fills the filter boxes from the whole page (every hero in it, most played first) and the friends of the teammate
    /// record, keeping what was picked when it is still there.
    /// </summary>
    public void SetFilterChoices(MatchHistoryPage page, IReadOnlyList<Core.Session.TeammateRow> friends, AssetCatalog assets)
    {
        int hero = HeroFilter?.Value ?? 0, friend = FriendFilter?.Value ?? 0;
        HeroFilters.Clear();
        HeroFilters.Add(new TrendOption("All heroes", 0));
        foreach (var g in page.Games.GroupBy(g => g.Entry.HeroId).OrderByDescending(g => g.Count()).ThenBy(g => assets.HeroName(g.Key)))
            HeroFilters.Add(new TrendOption($"{assets.HeroName(g.Key)} ({g.Count()})", g.Key));
        FriendFilters.Clear();
        FriendFilters.Add(new TrendOption("Anyone", 0));
        foreach (var f in friends.Where(f => f.MatchIds is { Count: > 0 }))
            FriendFilters.Add(new TrendOption($"with {(string.IsNullOrWhiteSpace(f.Name) ? "a friend" : f.Name)}", (int)f.AccountId));
        HasFriendFilters = FriendFilters.Count > 1;
        _heroFilter = HeroFilters.FirstOrDefault(o => o.Value == hero) ?? HeroFilters[0];
        _friendFilter = FriendFilters.FirstOrDefault(o => o.Value == friend) ?? FriendFilters[0];
        Raise(nameof(HeroFilter));
        Raise(nameof(FriendFilter));
    }

    /// <summary>The ranks the soul timelines can be compared with, highest first, then "Off".</summary>
    public ObservableCollection<TrendOption> GoalChoices { get; } = new();
    private TrendOption? _goal;
    private bool _lowRanks;
    /// <summary>The rank whose average souls each timeline shows as its gate; Value 0 is off.</summary>
    public TrendOption? Goal { get => _goal; set => Set(ref _goal, value); }
    /// <summary>Initiate and Seeker on the list (and for the overlay's goal); off keeps Acolyte the lowest.</summary>
    public bool IncludeLowRanks { get => _lowRanks; set => Set(ref _lowRanks, value); }

    private string _phaseTitle = "", _phaseVerdict = "";
    private bool _hasPhases;
    /// <summary>"PHASES AGAINST ORACLE · 9 GAMES".</summary>
    public string PhaseTitle { get => _phaseTitle; private set => Set(ref _phaseTitle, value); }
    /// <summary>"Mid game costs you the most: 1.2k souls a game behind Oracle."</summary>
    public string PhaseVerdict { get => _phaseVerdict; private set => Set(ref _phaseVerdict, value); }
    public bool HasPhases { get => _hasPhases; private set => Set(ref _hasPhases, value); }
    public ObservableCollection<PhaseCardViewModel> PhaseCards { get; } = new();
    private string _sourceTitle = "", _sourceVerdict = "";
    private bool _hasSources;
    /// <summary>"SOUL SOURCES AGAINST ORACLE · 12 GAMES".</summary>
    public string SourceTitle { get => _sourceTitle; private set => Set(ref _sourceTitle, value); }
    /// <summary>"Troopers cost you the most: 1.2k souls a game behind Oracle."</summary>
    public string SourceVerdict { get => _sourceVerdict; private set => Set(ref _sourceVerdict, value); }
    public bool HasSources { get => _hasSources; private set => Set(ref _hasSources, value); }
    public ObservableCollection<PhaseCardViewModel> SourceCards { get; } = new();
    private string _fightTitle = "", _fightVerdict = "";
    private bool _hasFight;
    /// <summary>"FIGHTS AGAINST ORACLE · 12 GAMES" (1.1).</summary>
    public string FightTitle { get => _fightTitle; private set => Set(ref _fightTitle, value); }
    /// <summary>"Damage is where you trail Oracle most: 1,020/min against 1,240/min."</summary>
    public string FightVerdict { get => _fightVerdict; private set => Set(ref _fightVerdict, value); }
    public bool HasFight { get => _hasFight; private set => Set(ref _hasFight, value); }
    public ObservableCollection<PhaseCardViewModel> FightCards { get; } = new();
    private string _at10Verdict = "";
    private double? _at10Delta;
    /// <summary>"By 10:00: 36 trooper kills and 4 denies a game, Oracle 41 and 5 (−12%, −20%) · 7 games" (1.1).</summary>
    public string At10Verdict { get => _at10Verdict; private set => Set(ref _at10Verdict, value); }
    /// <summary>The trooper kills' gap, for the verdict's colour.</summary>
    public double? At10Delta { get => _at10Delta; private set => Set(ref _at10Delta, value); }
    private string _deathTitle = "", _deathVerdict = "";
    private bool _hasDeaths;
    public string DeathTitle { get => _deathTitle; private set => Set(ref _deathTitle, value); }
    public string DeathVerdict { get => _deathVerdict; private set => Set(ref _deathVerdict, value); }
    public bool HasDeaths { get => _hasDeaths; private set => Set(ref _hasDeaths, value); }
    public ObservableCollection<PhaseCardViewModel> DeathCards { get; } = new();

    // ---- Matchup notes: your own note per enemy hero, edited here (saved to settings), shown on the overlay's lane card ----
    private TrendOption? _noteHero;
    private string _noteText = "";
    private bool _hasNotes;
    /// <summary>Every hero, by name, to write a note on.</summary>
    public ObservableCollection<TrendOption> NoteHeroes { get; } = new();
    public TrendOption? NoteHero { get => _noteHero; set => Set(ref _noteHero, value); }
    /// <summary>The picked hero's note; saved when the box loses focus.</summary>
    public string NoteText { get => _noteText; set => Set(ref _noteText, value); }
    public ObservableCollection<NoteRowViewModel> NoteRows { get; } = new();
    public bool HasNotes { get => _hasNotes; private set => Set(ref _hasNotes, value); }

    /// <summary>
    /// Fills the hero list (every playable hero, the page's and the noted ones too, so it is never empty) and the rows of
    /// written notes; keeps the picked hero, else picks the first noted one.
    /// </summary>
    public void SetNotes(IReadOnlyDictionary<int, string> notes, IEnumerable<int> pageHeroes, AssetCatalog assets)
    {
        int picked = NoteHero?.Value ?? 0;
        var ids = assets.Heroes.Where(h => h.Playable).Select(h => h.Id).Concat(pageHeroes).Concat(notes.Keys).Where(id => id > 0).Distinct()
            .Select(id => new TrendOption(assets.HeroName(id), id)).OrderBy(o => o.Text, StringComparer.OrdinalIgnoreCase).ToList();
        NoteHeroes.Clear();
        foreach (var o in ids) NoteHeroes.Add(o);
        NoteRows.Clear();
        foreach (var (hero, note) in notes.OrderBy(n => assets.HeroName(n.Key), StringComparer.OrdinalIgnoreCase))
            NoteRows.Add(new NoteRowViewModel(hero, assets.HeroName(hero), note));
        HasNotes = NoteRows.Count > 0;
        if (picked == 0) picked = NoteRows.FirstOrDefault()?.HeroId ?? 0;
        _noteHero = NoteHeroes.FirstOrDefault(o => o.Value == picked) ?? NoteHeroes.FirstOrDefault();
        _noteText = _noteHero is { } h ? MatchupNotes.For(notes, h.Value) ?? "" : "";
        Raise(nameof(NoteHero));
        Raise(nameof(NoteText));
    }

    // ---- Goals: your targets, edited here, and how often each was hit over the page's games ----
    private TargetSettings _targets = new();
    private string _targetSpmText = "", _targetDeathsText = "", _targetTroopersText = "", _targetsVerdict = "";
    private TrendOption? _targetPhase;
    private bool _hasTargetRates;
    /// <summary>The targets as last applied; <see cref="ReadTargets"/> turns the editors into new ones.</summary>
    public TargetSettings Targets => _targets;
    /// <summary>"500": souls a minute by 10:00; empty is off.</summary>
    public string TargetSpmText { get => _targetSpmText; set => Set(ref _targetSpmText, value); }
    /// <summary>"1": the most deaths before 10:00; empty is off.</summary>
    public string TargetDeathsText { get => _targetDeathsText; set => Set(ref _targetDeathsText, value); }
    /// <summary>The fewest troopers killed by 10:00 (1.1); blank is off.</summary>
    public string TargetTroopersText { get => _targetTroopersText; set => Set(ref _targetTroopersText, value); }
    public ObservableCollection<TrendOption> TargetPhases { get; } = new()
    {
        new TrendOption("Off", -1), new TrendOption(Phases.Name(GamePhase.Laning), (int)GamePhase.Laning),
        new TrendOption(Phases.Name(GamePhase.Mid), (int)GamePhase.Mid), new TrendOption(Phases.Name(GamePhase.Late), (int)GamePhase.Late),
    };
    public TrendOption? TargetPhase { get => _targetPhase; set => Set(ref _targetPhase, value); }
    public ObservableCollection<TargetRowViewModel> TargetRows { get; } = new();
    public bool HasTargetRates { get => _hasTargetRates; private set => Set(ref _hasTargetRates, value); }
    public string TargetsVerdict { get => _targetsVerdict; private set => Set(ref _targetsVerdict, value); }

    /// <summary>Fills the editors from <paramref name="t"/> and checks every game against it.</summary>
    public void SetTargets(TargetSettings t)
    {
        _targets = t;
        TargetSpmText = t.LaningSpm > 0 ? t.LaningSpm.ToString() : "";
        TargetDeathsText = t.MaxLaningDeaths is { } d ? d.ToString() : "";
        TargetTroopersText = t.MinTrooperKills > 0 ? t.MinTrooperKills.ToString() : "";
        TargetPhase = TargetPhases.First(o => o.Value == (t.FixPhase is { } p ? (int)p : -1));
        RefreshTargets();
    }

    /// <summary>The targets the editors say: a blank or unreadable number is off.</summary>
    public TargetSettings ReadTargets() => new()
    {
        LaningSpm = int.TryParse(TargetSpmText.Trim(), out var spm) && spm > 0 ? spm : 0,
        MaxLaningDeaths = int.TryParse(TargetDeathsText.Trim(), out var d) && d >= 0 ? d : null,
        FixPhase = TargetPhase is { Value: >= 0 } o ? (GamePhase)o.Value : null,
        MinTrooperKills = int.TryParse(TargetTroopersText.Trim(), out var k) && k > 0 ? k : 0,
    };

    /// <summary>Checks every game against the targets and pools the hit rates (newest first).</summary>
    public void RefreshTargets()
    {
        foreach (var g in Games) g.SetTargets(_targets);
        TargetRows.Clear();
        var rates = Targets.Any ? Core.History.Targets.Rates(Games.Select(g => g.TargetChecks).ToList()) : Array.Empty<TargetRate>();
        foreach (var r in rates) TargetRows.Add(new TargetRowViewModel(r, _targets));
        HasTargetRates = TargetRows.Count > 0;
        var worst = rates.Where(r => r.Games > 0).OrderBy(r => r.Rate).FirstOrDefault();
        TargetsVerdict = !_targets.Any ? "Set a target to have every game marked hit or missed."
            : worst is null ? "None of these games can be checked yet (a phase target needs a rank gate)."
            : worst.Rate >= 0.8 ? "Hitting every target in most games: time to raise one."
            : $"Hardest so far: {Core.History.Targets.Describe(worst.Kind, _targets).ToLowerInvariant()}, hit in {worst.Hits} of {worst.Games} games.";
    }

    private string _timingTitle = "", _timingVerdict = "";
    private bool _hasTimings;
    private AssetCatalog? _assets;
    /// <summary>"ITEM TIMINGS AGAINST ORACLE · 9 GAMES".</summary>
    public string TimingTitle { get => _timingTitle; private set => Set(ref _timingTitle, value); }
    /// <summary>"Furthest behind: Headhunter, 1:42 later than Oracle."</summary>
    public string TimingVerdict { get => _timingVerdict; private set => Set(ref _timingVerdict, value); }
    public bool HasTimings { get => _hasTimings; private set => Set(ref _hasTimings, value); }
    public ObservableCollection<ItemTimingRowViewModel> TimingRows { get; } = new();

    // Heroes that beat you: the enemy heroes with your worst records over the page, each with their counter items.
    private string _nemesesTitle = "";
    private bool _hasNemeses;
    public string NemesesTitle { get => _nemesesTitle; private set => Set(ref _nemesesTitle, value); }
    public bool HasNemeses { get => _hasNemeses; private set => Set(ref _hasNemeses, value); }
    public ObservableCollection<CounterRowViewModel> Nemeses { get; } = new();

    /// <summary>The page's nemeses, without their counter items yet (those load per row).</summary>
    public void SetNemeses(IReadOnlyList<Nemesis> nemeses, AssetCatalog assets)
    {
        Nemeses.Clear();
        foreach (var n in nemeses)
            Nemeses.Add(new CounterRowViewModel(n.EnemyHeroId, assets.HeroName(n.EnemyHeroId),
                $"you {n.Wins}–{n.Losses} against them · counter items for {assets.HeroName(n.MyHeroId)}", n.MyHeroId));
        NemesesTitle = $"HEROES THAT BEAT YOU · LAST {Games.Count} GAMES";
        HasNemeses = Nemeses.Count > 0;
    }
    /// <summary>Rows the item timings card shows: the items you buy most.</summary>
    public const int TimingRowCount = 8;

    /// <summary>Pools every game's item timings against <paramref name="rank"/>; clears the card when there are none.</summary>
    /// <summary>Per hero over the page: the core item skipped or bought late most often against the rank gate (0.7).</summary>
    public void RefreshBuild(string rank)
    {
        BuildRows.Clear();
        if (rank.Length > 0 && _assets is { } assets)
        {
            foreach (var hero in Games.Where(g => g.HasDetail && g.Purchases.Count > 0).GroupBy(g => g.HeroId).OrderByDescending(h => h.Count()))
            {
                if (BuildReview.Recurring(hero.Key, hero.Select(g => g.BuildResults).ToList()) is not { } r) continue;
                var chip = new ItemChipViewModel(r.ItemId, assets);
                BuildRows.Add(new BuildSuggestionViewModel(chip,
                    $"{assets.HeroName(r.HeroId)}: buy {chip.Name} by {Format.Clock(r.RankAt)} · skipped or late in {r.Times} of {r.Games} games, {rank} buys it then"));
            }
        }
        HasBuildRows = BuildRows.Count > 0;
        BuildPageTitle = $"BUILD CHANGES AGAINST {rank.ToUpperInvariant()} · LAST {Games.Count} GAMES";
    }

    /// <summary>
    /// Your build plans (0.7): checks every card on a planned hero and lists each plan with the page's record with and
    /// without it; fills the hero list for typing a plan by hand.
    /// </summary>
    public void SetPlans(IReadOnlyDictionary<int, List<long>> plans, AssetCatalog assets)
    {
        foreach (var g in Games) g.SetPlan(plans.TryGetValue(g.HeroId, out var p) ? p : null);
        var records = BuildPlans.Records(Games.Select(g => (g.HeroId, g.Entry.IsWin ? true : g.Entry.IsLoss ? false : (bool?)null, g.PlanCheck)))
            .ToDictionary(r => r.HeroId);
        PlanRows.Clear();
        foreach (var (hero, plan) in plans.OrderBy(p => assets.HeroName(p.Key), StringComparer.OrdinalIgnoreCase))
        {
            string record = !records.TryGetValue(hero, out var r) ? "No game on this page to check it against yet"
                : r.FollowedGames == 0 ? $"Not kept to in any of the {r.OtherGames} games here (won {r.OtherWins} of them)"
                : r.OtherGames == 0 ? $"Kept to it in all {r.FollowedGames} games here: won {r.FollowedWins}"
                : $"Kept to it in {r.FollowedGames} of {r.FollowedGames + r.OtherGames} games here: won {r.FollowedWins} of {r.FollowedGames}; " +
                  $"without it won {r.OtherWins} of {r.OtherGames}";
            PlanRows.Add(new PlanRowViewModel(hero, assets.HeroName(hero), plan.Select(id => new ItemChipViewModel(id, assets)).ToList(), record));
        }
        HasPlanRows = PlanRows.Count > 0;
        int picked = PlanHero?.Value ?? 0;
        PlanHeroes.Clear();
        foreach (var o in assets.Heroes.Where(h => h.Playable).Select(h => h.Id).Concat(Games.Select(g => g.HeroId)).Concat(plans.Keys)
                     .Where(id => id > 0).Distinct().Select(id => new TrendOption(assets.HeroName(id), id)).OrderBy(o => o.Text, StringComparer.OrdinalIgnoreCase))
            PlanHeroes.Add(o);
        _planHero = PlanHeroes.FirstOrDefault(o => o.Value == picked) ?? PlanHeroes.FirstOrDefault(o => o.Value == (Games.FirstOrDefault()?.HeroId ?? 0)) ?? PlanHeroes.FirstOrDefault();
        Raise(nameof(PlanHero));
    }

    /// <summary>
    /// The hero page's card (0.8): with one hero picked in the filter, your record, pace and KDA on it over the history
    /// rows, whether its pace is rising, its lane record and your plan's record; every section below is of its games.
    /// </summary>
    /// <summary>
    /// Heads the hero page: its record over the longer history (so the trend has games to split) and, so the card and
    /// the page agree, the record of the <paramref name="shown"/> games below it.
    /// </summary>
    public void SetHeroCard(int? heroId, IReadOnlyList<MatchHistoryEntry> history, IReadOnlyList<MatchHistoryEntry> shown, AssetCatalog assets)
    {
        if (heroId is not { } id || HeroOverview.Of(id, history) is not { } o)
        {
            HasHero = false;
            return;
        }
        HeroTitle = assets.HeroName(id).ToUpperInvariant();
        HeroIcon = new HeroIcon(id, assets.HeroName(id));
        var below = shown.Where(g => g.HeroId == id).ToList();
        HeroRecord = $"{o.Wins}–{o.Losses} · {Format.Pct(o.WinRate)} over your last {o.Games} {assets.HeroName(id)} {(o.Games == 1 ? "game" : "games")}" +
                     (below.Count > 0 && below.Count < o.Games
                         ? $" · the {below.Count} below: {below.Count(g => g.IsWin)}–{below.Count(g => g.IsLoss)}" : "");
        HeroPace = $"{o.SoulsPerMinute:0} souls/min · {o.Kda:0.00} KDA" +
                   (o.Trend is { } t ? $" · last {HeroOverview.RecentGames} games {(t >= 0 ? "+" : "−")}{Math.Abs(t) * 100:0}% souls/min on the ones before" : "");
        HeroLane = LaneRows.FirstOrDefault(r => r.HeroId == id) is { } lane ? "Lane: " + lane.Line : "Lane: no game here with lane data yet";
        HeroPlan = PlanRows.FirstOrDefault(r => r.HeroId == id) is { } plan ? "Your plan: " + plan.Record : "No build plan for it yet: open a game and use its build, or type one below";
        Raise(nameof(HeroTitle)); Raise(nameof(HeroIcon)); Raise(nameof(HeroRecord)); Raise(nameof(HeroPace)); Raise(nameof(HeroLane)); Raise(nameof(HeroPlan));
        HasHero = true;
    }

    private bool _hasHero;
    public bool HasHero { get => _hasHero; private set => Set(ref _hasHero, value); }
    public string HeroTitle { get; private set; } = "";
    public HeroIcon? HeroIcon { get; private set; }
    public string HeroRecord { get; private set; } = "";
    public string HeroPace { get; private set; } = "";
    public string HeroLane { get; private set; } = "";
    public string HeroPlan { get; private set; } = "";

    public ObservableCollection<PlanRowViewModel> PlanRows { get; } = new();
    public ObservableCollection<TrendOption> PlanHeroes { get; } = new();
    private TrendOption? _planHero;
    private bool _hasPlanRows;
    private string _planInput = "";
    public TrendOption? PlanHero { get => _planHero; set => Set(ref _planHero, value); }
    public bool HasPlanRows { get => _hasPlanRows; private set => Set(ref _hasPlanRows, value); }
    /// <summary>A plan typed by hand: item names in order, separated by commas.</summary>
    public string PlanInput { get => _planInput; set => Set(ref _planInput, value); }

    public ObservableCollection<BuildSuggestionViewModel> BuildRows { get; } = new();
    private bool _hasBuildRows;
    private string _buildPageTitle = "";
    public bool HasBuildRows { get => _hasBuildRows; private set => Set(ref _hasBuildRows, value); }
    public string BuildPageTitle { get => _buildPageTitle; private set => Set(ref _buildPageTitle, value); }

    public void RefreshItemTimings(string rank)
    {
        var games = Games.Select(g => g.TimingResults).Where(r => r.Count > 0).ToList();
        TimingRows.Clear();
        if (rank.Length == 0 || games.Count == 0 || _assets is not { } assets) { HasTimings = false; TimingVerdict = ""; return; }
        var totals = ItemTimings.Total(games);
        foreach (var t in totals.Take(TimingRowCount)) TimingRows.Add(new ItemTimingRowViewModel(t, assets));
        TimingTitle = $"ITEM TIMINGS AGAINST {rank.ToUpperInvariant()} · {games.Count} {(games.Count == 1 ? "GAME" : "GAMES")}";
        TimingVerdict = ItemTimings.Latest(totals) is { } late
            ? $"Furthest behind: {assets.ItemName(late.ItemId)}, {Format.Clock(late.Difference)} later than {rank} over {late.Games} games."
            : $"No item you buy often is more than {ItemTimings.OnTime.TotalSeconds:0} s behind {rank}.";
        HasTimings = true;
    }

    /// <summary>Pools every game's phases against <paramref name="rank"/>; clears the card when there are none.</summary>
    public void RefreshPhases(string rank)
    {
        var games = Games.Select(g => g.PhaseResults).Where(p => p.Count > 0).ToList();
        PhaseCards.Clear();
        if (rank.Length == 0 || games.Count == 0) { HasPhases = false; PhaseVerdict = ""; return; }
        var totals = Phases.Total(games);
        var weakest = Phases.Weakest(totals);
        foreach (var t in totals) PhaseCards.Add(new PhaseCardViewModel(t, rank, ReferenceEquals(t, weakest)));
        PhaseTitle = $"PHASES AGAINST {rank.ToUpperInvariant()} · {games.Count} {(games.Count == 1 ? "GAME" : "GAMES")}";
        PhaseVerdict = weakest is { } w
            ? $"{Phases.Name(w.Phase)} costs you the most: {Format.Count((int)Math.Round(w.ShortfallPerGame))} souls a game behind {rank}."
            : totals.All(t => t.Delta is >= 0)
                ? $"Ahead of {rank} in every phase: try a higher rank gate."
                : $"Not enough games behind {rank} in one phase to call it yet.";
        HasPhases = true;
    }

    /// <summary>Pools every game's deaths (against <paramref name="rank"/> when one is picked); clears the card without death times.</summary>
    public void RefreshDeaths(string rank)
    {
        var games = Games.Where(g => g.Detail?.DeathTimes is not null).Select(g => g.DeathResults).ToList();
        DeathCards.Clear();
        if (games.Count == 0) { HasDeaths = false; DeathVerdict = ""; return; }
        var t = DeathReview.Total(games);
        string n(int count) => $"{count} {(count == 1 ? "game" : "games")}";
        DeathCards.Add(PhaseCardViewModel.Stat("DEATHS", $"{t.DeathsPerGame:0.0} a game", $"dead {Format.Clock(t.DeadPerGame)} a game",
            $"{t.Deaths} deaths", n(t.Games), false));
        DeathCards.Add(PhaseCardViewModel.Stat("WHILE DEAD",
            t.GateGainedPerGame is { } g ? Format.Count((int)Math.Round(g)) : "–",
            t.GateGainedPerGame is null ? "pick a rank gate" : $"souls a game the {rank} gate",
            t.GateGainedPerGame is null ? "" : "gained while you waited", n(t.WithGate > 0 ? t.WithGate : t.Games), false));
        bool stash = t.WithUnspent > 0 && t.BigStashShare >= DeathReview.BigStashCallout;
        DeathCards.Add(PhaseCardViewModel.Stat("UNSPENT AT DEATH", t.AverageUnspent is { } u ? $"~{Format.Count((int)Math.Round(u))}" : "–",
            "souls on average", $"{t.BigStash} of {t.WithUnspent} with {Format.Count(DeathReview.BigStash)}+", n(t.Games), stash));
        DeathTitle = $"DEATHS · {n(t.Games).ToUpperInvariant()}";
        DeathVerdict = t.Deaths == 0 ? "No deaths on this page."
            : stash ? $"Spend before you fight: {t.BigStash} of {t.WithUnspent} deaths came with {Format.Count(DeathReview.BigStash)} or more souls unspent."
            : t.GateGainedPerGame is { } lost ? $"Each game you spent {Format.Clock(t.DeadPerGame)} dead, while the {rank} gate gained {Format.Count((int)Math.Round(lost))} souls."
            : $"Each game you spent {Format.Clock(t.DeadPerGame)} dead. Pick a rank gate to see the souls it gained meanwhile.";
        HasDeaths = true;
    }

    /// <summary>Pools every game's souls by source against <paramref name="rank"/>; clears the card when there are none.</summary>
    public void RefreshSources(string rank)
    {
        var games = Games.Select(g => g.SourceResults).Where(r => r.Count > 0).ToList();
        SourceCards.Clear();
        if (rank.Length == 0 || games.Count == 0) { HasSources = false; SourceVerdict = ""; return; }
        var totals = SoulSourceStats.Total(games);
        var costliest = SoulSourceStats.Costliest(totals);
        foreach (var t in totals) SourceCards.Add(PhaseCardViewModel.Source(t, rank, ReferenceEquals(t, costliest)));
        SourceTitle = $"SOUL SOURCES AGAINST {rank.ToUpperInvariant()} · {games.Count} {(games.Count == 1 ? "GAME" : "GAMES")}";
        SourceVerdict = costliest is { } c
            ? $"{SoulSourceStats.Name(c.Source)} cost you the most: {Format.Count((int)Math.Round(c.ShortfallPerGame))} souls a game behind {rank}" +
              $" ({c.Spm:0}/min against {c.ExpectedSpm:0}/min)."
            : totals.All(t => t.Delta is >= 0)
                ? $"Level with or ahead of {rank} from every source."
                : $"Not enough games to name the source that costs you the most yet.";
        HasSources = true;
    }

    /// <summary>Averages every game's troopers killed and denies by 10:00 against <paramref name="rank"/> (1.1).</summary>
    public void RefreshAt10(string rank)
    {
        var avg = rank.Length == 0 ? null : LaneAt10.Average(Games.Select(g => g.At10Result).OfType<LaneAt10Result>());
        At10Delta = avg?.TrooperDelta;
        At10Verdict = avg is not { } a ? ""
            : $"By 10:00: {a.TrooperKills:0} trooper kills and {a.Denies:0.#} denies a game, {rank} {a.RankTrooperKills:0} and {a.RankDenies:0.#}" +
              $" ({Format.Signed(a.TrooperDelta ?? 0)}, {Format.Signed(a.DenyDelta ?? 0)}) · {a.Games} {(a.Games == 1 ? "game" : "games")}";
    }

    /// <summary>Pools every game's fight numbers against <paramref name="rank"/> (1.1); clears the card when there are none.</summary>
    public void RefreshFight(string rank)
    {
        var games = Games.Select(g => g.FightResults).Where(r => r.Count > 0).ToList();
        FightCards.Clear();
        if (rank.Length == 0 || games.Count == 0) { HasFight = false; FightVerdict = ""; return; }
        var totals = FightStatsMath.Total(games);
        var weakest = FightStatsMath.Weakest(totals);
        foreach (var t in totals) FightCards.Add(PhaseCardViewModel.Fight(t, rank, ReferenceEquals(t, weakest)));
        FightTitle = $"FIGHTS AGAINST {rank.ToUpperInvariant()} · {games.Count} {(games.Count == 1 ? "GAME" : "GAMES")}";
        FightVerdict = weakest is { } w
            ? $"{FightStatsMath.Name(w.Stat)} is where you trail {rank} most: {FightStatsMath.FormatRate(w.Stat, w.Rate)} against {FightStatsMath.FormatRate(w.Stat, w.ExpectedRate)}."
            : totals.Where(t => FightStatsMath.Judged(t.Stat)).All(t => t.Delta is null or >= -FightStatsMath.Level)
                ? $"Level with or ahead of {rank} in damage, objective damage and accuracy."
                : "Not enough games to name the weakest yet.";
        HasFight = true;
    }

    /// <summary>Fills the rank list for <see cref="IncludeLowRanks"/> and selects <paramref name="tier"/> (0 for off).</summary>
    public void SetGoalChoices(int tier)
    {
        GoalChoices.Clear();
        foreach (var t in RankGoal.Choices(_lowRanks)) GoalChoices.Add(new TrendOption(RankGoal.Name(t), t));
        GoalChoices.Add(new TrendOption("Off", 0));
        Goal = GoalChoices.FirstOrDefault(c => c.Value == tier) ?? GoalChoices[^1];
    }

    public void Load(MatchHistoryPage page, AssetCatalog assets, ItemIcons? icons, DateTimeOffset now)
    {
        _assets = assets;
        var s = page.Summary;
        Rank = Format.Rank(page.Rank.Current);
        var parts = new List<string>();
        if (page.Rank.Peak is { } peak) parts.Add($"peak {Format.Rank(peak)}");
        if (page.Rank.NetChange is { } change) parts.Add($"{(change >= 0 ? "+" : "−")}{Math.Abs(change)} in 30 days");
        RankLine = parts.Count > 0 ? string.Join(" · ", parts) : "no ranked games in 30 days";
        RankPoints = Sparkline(page.Rank);
        WinRate = s.Wins + s.Losses > 0 ? Format.Pct(s.WinRate) : "–";
        Record = $"{s.Wins}W {s.Losses}L · {s.Games} games";
        Kda = s.Games > 0 ? s.Kda.ToString("0.00") : "–";
        KdaLine = $"{s.AvgKills:0.0} / {s.AvgDeaths:0.0} / {s.AvgAssists:0.0} per game";
        GamesTitle = $"Recent games · {s.Games}";

        LaneRows.Clear();
        var lanes = HistoryMath.LaneRecords(page.Games.Where(g => g.Detail is not null)
            .Select(g => (g.Entry.HeroId, HistoryMath.Lane(g.Detail!, g.Entry.Duration))));
        foreach (var r in lanes)
            LaneRows.Add(new HeroUsageViewModel(r.HeroId, assets.HeroName(r.HeroId),
                $"lane won {r.Won} of {r.Games} · {(r.AverageDiff >= 0 ? "+" : "−")}{Format.Count((int)Math.Round(Math.Abs(r.AverageDiff)))} souls at 10:00 on average"));
        HasLaneRows = LaneRows.Count > 0;
        LaneTitle = $"LANING · LAST {page.Games.Count} GAMES";

        MainHeroes.Clear();
        foreach (var h in s.TopHeroes)
            MainHeroes.Add(new HeroUsageViewModel(h.HeroId, assets.HeroName(h.HeroId), $"{h.Games} {(h.Games == 1 ? "game" : "games")} · {Format.Pct(h.WinRate)}"));
        LastResults.Clear();
        foreach (var r in s.LastResults) LastResults.Add(r is true ? WinBrush : r is false ? LossBrush : NeutralBrush);

        Trends.Load(page.History ?? page.Games.Select(g => g.Entry).ToList(), assets, icons, now);
        Games.Clear();
        foreach (var g in page.Games) Games.Add(new GameCardViewModel(g, assets, now, Marks(g.Entry.MatchId)));
        foreach (var card in Games) card.SetCompareChoices(page.Games, assets);
        if (Games.Count > 0) Games[0].IsExpanded = true;
        Processing.Clear();
        foreach (var p in page.Processing ?? Array.Empty<PlayedMatch>()) Processing.Add(new ProcessingCardViewModel(p, assets, now));
        RefreshIcons(icons);

        HasData = s.Games > 0 || Processing.Count > 0;
        ProcessingText = Processing.Count switch
        {
            0 => "",
            1 => "1 match processing · deadlock-api has not stored it yet",
            var n => $"{n} matches processing · deadlock-api has not stored them yet",
        };
        ProcessingTip = string.Join("\n", Processing.Select(p => $"{p.Hero.Name} · {(p.DurationText == "by id" ? "added by id" : p.DurationText)} · ended {p.TimeAgo} · match {p.MatchId}"))
                        + "\n\nTo hurry them: open each in Deadlock's in-game match history, then Send my matches to deadlock-api, or add one by its id. " +
                        "A match not stored 48 hours after it ended is asked for one last time and then dropped.";
        Raise(nameof(HasProcessing));
        Status = HasData ? "" : "No games yet. Matches show here once the API has your match history.";
    }

    /// <summary>Picks up icons that have loaded since the last call. False once nothing is waiting any more.</summary>
    public bool RefreshIcons(ItemIcons? icons)
    {
        if (icons is null) return false;
        bool waiting = false;
        foreach (var h in MainHeroes) waiting |= h.Refresh(icons);
        foreach (var h in LaneRows) waiting |= h.Refresh(icons);
        if (HeroIcon is { } hi) waiting |= hi.Refresh(icons);
        foreach (var g in Games) waiting |= g.RefreshIcons(icons);
        foreach (var p in Processing) waiting |= p.Hero.Refresh(icons);
        foreach (var r in BuildRows) waiting |= r.Chip.Refresh(icons);
        foreach (var r in PlanRows) foreach (var c in r.Items) waiting |= c.Refresh(icons);
        waiting |= Trends.RefreshIcons(icons);
        foreach (var r in TimingRows) waiting |= r.Chip.Refresh(icons);
        return waiting;
    }

    private static PointCollection Sparkline(RankTrend trend)
    {
        const double w = 160, h = 36;
        var pts = new PointCollection();
        if (trend.Points.Count > 1)
        {
            var idx = trend.Points.Select(p => (double)HistoryMath.BadgeIndex(p.Badge)).ToList();
            double lo = idx.Min() - 1, hi = idx.Max() + 1;
            for (int i = 0; i < idx.Count; i++)
                pts.Add(new System.Windows.Point(i * w / (idx.Count - 1), h - (idx[i] - lo) / (hi - lo) * h));
        }
        pts.Freeze();
        return pts;
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

/// <summary>An icon that may still be loading: the image once it has, the name's initial until then.</summary>
public abstract class IconViewModel : ObservableObject
{
    private ImageSource? _icon;
    public ImageSource? Icon { get => _icon; protected set => Set(ref _icon, value); }
    public abstract string Initial { get; }
}

public sealed class HeroUsageViewModel : IconViewModel
{
    public HeroUsageViewModel(int heroId, string name, string line) { HeroId = heroId; Name = name; Line = line; }
    public int HeroId { get; }
    public string Name { get; }
    /// <summary>"8 games · 62%".</summary>
    public string Line { get; }
    public override string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public bool Refresh(ItemIcons icons) { Icon ??= icons.GetHero(HeroId); return Icon is null && icons.Enabled; }
}

/// <summary>An item as a small square: its icon, or its initial on its slot's colour until the icon loads.</summary>
public sealed class ItemChipViewModel : IconViewModel
{
    public ItemChipViewModel(long itemId, AssetCatalog assets)
    {
        ItemId = itemId;
        var item = assets.Item(itemId);
        Name = assets.ItemName(itemId);
        Color = Converters.SpikeColor(item?.Slot);
        Fill = Converters.SpikeFill(item?.Slot, 0x59); // strong enough to read under a white icon
        Cost = item?.Cost ?? 0;
    }
    public long ItemId { get; }
    public string Name { get; }
    public int Cost { get; }
    public Brush Color { get; }
    public Brush Fill { get; }
    public override string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public bool Refresh(ItemIcons icons) { Icon ??= icons.Get(ItemId); return Icon is null && icons.Enabled; }
}

/// <summary>One line of the purchase timeline: "12:31  [icon] Leech", and when it was sold, if it was.</summary>
public sealed class PurchaseViewModel : ObservableObject
{
    private string _rankText = "";
    private double? _gap;

    public PurchaseViewModel(MatchItem p, AssetCatalog assets)
    {
        Item = p;
        Chip = new ItemChipViewModel(p.ItemId, assets);
        At = p.BoughtAt;
        TimeText = Format.Clock(p.BoughtAt);
        SoldText = p.SoldAt is { } s ? $"sold {Format.Clock(s)}" : "";
    }
    public ItemChipViewModel Chip { get; }
    public TimeSpan At { get; }
    public string TimeText { get; }
    public string SoldText { get; }
    public bool Sold => SoldText.Length > 0;
    public MatchItem Item { get; }
    /// <summary>"Oracle 12:30 · +1:42": the rank's average buy time and your gap to it; empty when not compared.</summary>
    public string RankText { get => _rankText; private set => Set(ref _rankText, value); }
    /// <summary>The gap in seconds, positive when you were later, for its colour.</summary>
    public double? Gap { get => _gap; private set => Set(ref _gap, value); }

    public void SetTiming(ItemTimingResult? r, string rank)
    {
        RankText = r is null ? "" : $"{rank} {Format.Clock(r.Rank)} · {Format.SignedClock(r.Difference)}";
        Gap = r?.Difference.TotalSeconds;
    }
}

/// <summary>One item in the item timings card: your average buy time over the page's games against the rank's.</summary>
public sealed class ItemTimingRowViewModel
{
    public ItemTimingRowViewModel(ItemTimingTotal t, AssetCatalog assets)
    {
        Chip = new ItemChipViewModel(t.ItemId, assets);
        Games = t.Games.ToString();
        You = Format.Clock(t.You);
        Rank = Format.Clock(t.Rank);
        GapText = Format.SignedClock(t.Difference);
        Gap = t.Difference.TotalSeconds;
    }
    public ItemChipViewModel Chip { get; }
    public string Games { get; }
    public string You { get; }
    public string Rank { get; }
    public string GapText { get; }
    public double Gap { get; }
}

/// <summary>A player in a card's team columns: hero and "5/2/7", you in bold; their souls on hover.</summary>
public sealed record PlayerLineViewModel(string Hero, string Kda, string Souls, bool IsMe);

/// <summary>One counter item on a row: its chip, how many points it adds and, in a game, whether you bought it.</summary>
public sealed class CounterItemLineViewModel
{
    public CounterItemLineViewModel(CounterItem c, AssetCatalog assets, bool? bought, string myHero, string enemyHero)
    {
        Chip = new ItemChipViewModel(c.ItemId, assets);
        LiftText = $"+{c.Lift * 100:0.0}";
        BoughtText = bought switch { true => "bought", false => "not bought", null => "" };
        Bought = bought;
        Tooltip = $"{Chip.Name}: {myHero} players win {c.Lift * 100:0.0} points more often with it when {enemyHero} is on the other team " +
                  $"than they do with it otherwise ({c.Matches:N0} games, every rank, last 30 days; the matchup's own edge taken out)";
    }

    public ItemChipViewModel Chip { get; }
    public string LiftText { get; }
    public string BoughtText { get; }
    /// <summary>True bought, false not bought, null on the page card (no single game).</summary>
    public bool? Bought { get; }
    public string Tooltip { get; }
}

/// <summary>An enemy hero and its counter items: on an opened game (bought or not) or on the page's "heroes that beat you".</summary>
public sealed class CounterRowViewModel : ObservableObject
{
    private string _status = "loading…";

    public CounterRowViewModel(int enemyHeroId, string heroName, string line = "", int myHeroId = 0)
    {
        EnemyHeroId = enemyHeroId;
        HeroName = heroName;
        Line = line;
        MyHeroId = myHeroId;
    }

    public int EnemyHeroId { get; }
    public int MyHeroId { get; }
    public string HeroName { get; }
    /// <summary>The page card's "you 1–4 against them · counter items for Haze"; empty on a game.</summary>
    public string Line { get; }
    public ObservableCollection<CounterItemLineViewModel> Items { get; } = new();
    /// <summary>"loading…", "no clear counter item" or empty once items show.</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    public void SetItems(IReadOnlyList<CounterItem>? items, AssetCatalog assets, string myHero, Func<long, bool?> bought, int max = 3)
    {
        Items.Clear();
        if (items is null) { Status = "counter items unavailable"; return; }
        foreach (var c in items.Take(max)) Items.Add(new CounterItemLineViewModel(c, assets, bought(c.ItemId), myHero, HeroName));
        Status = Items.Count == 0 ? "no clear counter item" : "";
    }
}

public sealed class GameCardViewModel : ObservableObject
{
    private AssetCatalog? _momentAssets;
    private TimeSpan? _pickedTime;
    private TimelineMoment? _moment;

    /// <summary>The moment picked on the soul timeline (0.6); setting it fills the bubble the chart draws at the line.</summary>
    public TimeSpan? PickedTime
    {
        get => _pickedTime;
        set
        {
            if (!Set(ref _pickedTime, value)) return;
            if (value is not { } t || Detail is not { } d || _momentAssets is not { } assets) { Moment = null; return; }
            var m = HistoryMath.Moment(d, t);
            TimelineMomentRow Row(MomentWorth p) => new(assets.HeroName(p.HeroId), Format.Count(p.NetWorth), p.IsMe);
            int gap = m.TeamTotal - m.EnemyTotal;
            Moment = new TimelineMoment(
                $"{(int)t.TotalMinutes}:{t.Seconds:00} · your team {Format.Count(m.TeamTotal)} vs {Format.Count(m.EnemyTotal)}",
                $"({(gap >= 0 ? "+" : "−")}{Format.Count(Math.Abs(gap))})", gap >= 0,
                m.Team.Select(Row).ToList(), m.Enemies.Select(Row).ToList(),
                m.Missing > 0 ? $"{m.Missing} without a timeline: Refresh to load them" : null);
        }
    }
    /// <summary>Every player's net worth at <see cref="PickedTime"/>, for the chart's bubble; null when nothing is picked.</summary>
    public TimelineMoment? Moment { get => _moment; private set => Set(ref _moment, value); }
    private static Brush WinEdge => Themes.Palette.Good;
    private static Brush LossEdge => Themes.Palette.Bad;
    private static readonly Brush OtherEdge = Frozen(Color.FromRgb(0x5A, 0x63, 0x70));

    private readonly HeroIcon _hero;
    private readonly int _netWorth;
    private bool _expanded;
    private IReadOnlyList<NetWorthPoint> _expected = Array.Empty<NetWorthPoint>();
    private string _expectedLabel = "", _goalText = "";
    private double? _goalDelta;
    private IReadOnlyList<TimelineMarker> _markers = Array.Empty<TimelineMarker>();

    public GameCardViewModel(HistoryGame g, AssetCatalog assets, DateTimeOffset now, IReadOnlyList<TimeSpan>? marks = null)
    {
        _marks = marks ?? Array.Empty<TimeSpan>();
        _cost = assets.ItemCost;
        _buildAssets = assets;
        var e = g.Entry;
        _game = g;
        _now = now;
        Entry = e;
        HeroName = assets.HeroName(e.HeroId);
        MatchId = e.MatchId;
        ResultText = e.IsWin ? "VICTORY" : e.IsLoss ? (e.Abandoned ? "LEFT" : "DEFEAT") : "NOT SCORED";
        IsStreetBrawl = e.IsStreetBrawl;
        NotComparable = GameSanity.NotComparable(e.GameMode, g.Detail, e.Duration, e.NetWorth);
        Edge = e.IsWin ? WinEdge : e.IsLoss ? LossEdge : OtherEdge;
        TimeAgo = Ago(now - (e.StartTime + e.Duration));
        DurationText = Format.Clock(e.Duration);
        _hero = new HeroIcon(e.HeroId, assets.HeroName(e.HeroId));
        KdaLine = $"{e.Kills} / {e.Deaths} / {e.Assists}";
        KdaRatio = $"{g.Kda:0.00} KDA";
        SoulsText = $"{Format.Count(e.NetWorth)} souls";
        SoulsShort = Format.Count(e.NetWorth);
        _netWorth = e.NetWorth;
        SpmText = $"{g.SoulsPerMinute:0}/min";
        Duration = e.Duration;

        if (g.Detail is { } d)
        {
            HasDetail = true;
            LevelText = d.Level is { } lvl ? lvl.ToString() : "";
            LastHitsText = d.LastHits is { } lh ? $"{lh} last hits" + (d.Denies is { } dn ? $" · {dn} denies" : "") : "";
            TeamRankText = d.TeamSize > 0 ? $"{Format.Ordinal(d.TeamSoulsRank)} of {d.TeamSize} in souls" : "";
            BadgeText = d.AverageBadge > 0 ? $"lobby {Format.Rank(d.AverageBadge)}" : "";
            foreach (var p in d.Team) Team.Add(Line(p, assets));
            foreach (var p in d.Enemies) Enemies.Add(Line(p, assets));
            Souls = HistoryMath.FromZero(d.Souls ?? Array.Empty<NetWorthPoint>()); // details cached before the parser added 0:00 lack it
            // Abilities share the item list in the metadata: only shop items make the timeline.
            foreach (var p in (d.Purchases ?? Array.Empty<MatchItem>()).Where(p => assets.Item(p.ItemId) is { Slot: not "ability" } || assets.Item(p.ItemId) is null))
                Purchases.Add(new PurchaseViewModel(p, assets));
            foreach (var id in d.FinalItems.Where(id => assets.Item(id) is not { Slot: "ability" })) Items.Add(new ItemChipViewModel(id, assets));
            Detail = d;
            _momentAssets = assets;
            if (HistoryMath.Lane(d, e.Duration) is { } lane)
            {
                _laneOpponents = lane.OpponentHeroes;
                LaneMine = lane.Mine;
                LaneTheirs = lane.Opponents;
                var names = string.Join(" and ", lane.OpponentHeroes.Select(assets.HeroName));
                LaneLabel = lane.OpponentHeroes.Count > 1 ? "their average" : assets.HeroName(lane.OpponentHeroes[0]);
                string Diff(int minute) => lane.DiffAt(TimeSpan.FromMinutes(minute)) is { } v
                    ? $"{(v >= 0 ? "+" : "−")}{Format.Count(Math.Abs(v))} at {minute}:00" : "";
                var diffs = string.Join(", ", new[] { Diff(5), Diff(10) }.Where(x => x.Length > 0));
                LaneText = $"Lane against {names}" + (diffs.Length > 0 ? $": {diffs}" : "") +
                           lane.Won switch { true => " · lane won", false => " · lane lost", _ => "" };
            }
            TeamWorth = HistoryMath.TeamWorth(d, e.Duration);
            if (TeamWorth.Count > 1)
            {
                Swing = HistoryMath.BiggestSwing(TeamWorth, SwingWindow);
                TeamWorthText = TeamLine(TeamWorth, Swing);
            }
            if (d.Sources is { } src && e.Duration >= SoulSourceStats.MinDuration)
            {
                var split = SoulSourceStats.Split(src, e.NetWorth);
                SourcesText = "Souls from: " + string.Join(" · ", SoulSourceStats.All.Select(x => $"{SoulSourceStats.Name(x).ToLowerInvariant()} {Format.Count(split[x])}")) +
                              (src.LostOnDeath > 0 ? $" · {Format.Count(src.LostOnDeath)} lost on death" : "");
            }
            foreach (var enemy in d.Enemies.Where(p => p.HeroId > 0).Select(p => p.HeroId).Distinct())
                Counters.Add(new CounterRowViewModel(enemy, assets.HeroName(enemy)));
        }
        else
        {
            LevelText = LastHitsText = TeamRankText = BadgeText = "";
            Souls = Array.Empty<NetWorthPoint>();
        }
        SetDeaths(null, "");
        BuildMarkers();
    }

    private readonly HistoryGame _game;
    private readonly DateTimeOffset _now;
    private IReadOnlyList<HistoryGame> _others = Array.Empty<HistoryGame>();
    private HistoryGame? _best;
    private TrendOption? _compareWith;
    private IReadOnlyList<NetWorthPoint> _compared = Array.Empty<NetWorthPoint>();
    private string _comparedLabel = "", _compareText = "";
    private double? _compareDelta;
    private TimeSpan _compareDuration;
    private bool _hasCompare;

    /// <summary>The games this one can be compared with (0.8): none, your best on the hero, then every other game with a soul timeline.</summary>
    public ObservableCollection<TrendOption> CompareChoices { get; } = new();
    public bool HasCompare { get => _hasCompare; private set => Set(ref _hasCompare, value); }
    public TrendOption? CompareWith { get => _compareWith; set { if (Set(ref _compareWith, value)) Compare(); } }
    /// <summary>The other game's souls, drawn dashed against this game's on the comparison chart.</summary>
    public IReadOnlyList<NetWorthPoint> Compared { get => _compared; private set => Set(ref _compared, value); }
    public string ComparedLabel { get => _comparedLabel; private set => Set(ref _comparedLabel, value); }
    /// <summary>"At 31:10 you were 4.2k behind that game · the gap opened 8:00–11:00 (−2.1k) · widest −5k at 27:00".</summary>
    public string CompareText { get => _compareText; private set => Set(ref _compareText, value); }
    /// <summary>The gap at the end as a share of the other game's souls then, for the line's colour.</summary>
    public double? CompareDelta { get => _compareDelta; private set => Set(ref _compareDelta, value); }
    /// <summary>The longer of the two games, so the chart covers both.</summary>
    public TimeSpan CompareDuration { get => _compareDuration; private set => Set(ref _compareDuration, value); }

    /// <summary>Offers <paramref name="games"/> (the page's) to compare with and picks your best game on this hero when there is one.</summary>
    public void SetCompareChoices(IReadOnlyList<HistoryGame> games, AssetCatalog assets)
    {
        _others = games.Where(o => o.Entry.MatchId != MatchId && o.Detail?.Souls is { Count: > 1 }).ToList();
        CompareChoices.Clear();
        HasCompare = Souls.Count > 1 && _others.Count > 0;
        if (!HasCompare) { CompareWith = null; return; }
        _best = GameComparison.Best(_others, _game);
        var none = new TrendOption("None", -1);
        CompareChoices.Add(none);
        TrendOption? best = null;
        if (_best is not null)
            CompareChoices.Add(best = new TrendOption($"Your best {HeroName} game ({_best.SoulsPerMinute:0}/min)", _others.ToList().IndexOf(_best)));
        for (int i = 0; i < _others.Count; i++)
        {
            var o = _others[i];
            var result = o.Entry.IsWin ? "win" : o.Entry.IsLoss ? "loss" : "not scored";
            CompareChoices.Add(new TrendOption($"{assets.HeroName(o.Entry.HeroId)} · {result} · {Ago(_now - (o.Entry.StartTime + o.Entry.Duration))} · {o.SoulsPerMinute:0}/min", i));
        }
        CompareWith = best ?? none;
    }

    private void Compare()
    {
        if (CompareWith is not { Value: >= 0 } pick || pick.Value >= _others.Count)
        {
            Compared = Array.Empty<NetWorthPoint>();
            ComparedLabel = CompareText = "";
            CompareDelta = null;
            CompareDuration = Duration;
            return;
        }
        var other = _others[pick.Value];
        var souls = HistoryMath.FromZero(other.Detail!.Souls!);
        Compared = souls;
        CompareDuration = other.Entry.Duration > Duration ? other.Entry.Duration : Duration;
        ComparedLabel = ReferenceEquals(other, _best) ? "your best" : "that game";
        var c = GameComparison.Of(Souls, souls);
        if (c is null) { CompareText = "Too short to compare."; CompareDelta = null; return; }
        static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        static string Signed(int v) => $"{(v >= 0 ? "+" : "−")}{Format.Count(Math.Abs(v))}";
        string which = ReferenceEquals(other, _best) ? "your best game" : "that game";
        CompareText = (c.Gap == 0 ? $"At {Clock(c.Until)} you were level with {which}" :
                          $"At {Clock(c.Until)} you were {Format.Count(Math.Abs(c.Gap))} souls {(c.Gap > 0 ? "ahead of" : "behind")} {which}") +
                      (c.OpenedBy != 0 ? $" · the gap opened {Clock(c.OpenedFrom)}–{Clock(c.OpenedTo)} ({Signed(c.OpenedBy)})" : "") +
                      (c.Widest != c.Gap ? $" · widest {Signed(c.Widest)} at {Clock(c.WidestAt)}" : "");
        int theirs = HistoryMath.SoulsAt(souls, c.Until) ?? 0;
        CompareDelta = theirs > 0 ? (double)c.Gap / theirs : null;
    }

    /// <summary>Your souls in laning (0:00–10:00) and your lane opponents' average (0.7); empty without lane data.</summary>
    public IReadOnlyList<NetWorthPoint> LaneMine { get; } = Array.Empty<NetWorthPoint>();
    public IReadOnlyList<NetWorthPoint> LaneTheirs { get; } = Array.Empty<NetWorthPoint>();
    public bool HasLane => LaneMine.Count > 1;
    /// <summary>The opponents' line's label: their hero, or "their average" for two.</summary>
    public string LaneLabel { get; } = "";
    /// <summary>"Lane against Lady Geist and Paradox: +500 at 5:00, +2k at 10:00 · lane won".</summary>
    public string LaneText { get; } = "";

    /// <summary>How far apart the two ends of the team graph's biggest swing may be.</summary>
    private static readonly TimeSpan SwingWindow = TimeSpan.FromMinutes(3);

    /// <summary>Both teams' total souls through the match (0.7); empty when a player's series is missing.</summary>
    public IReadOnlyList<TeamWorthPoint> TeamWorth { get; } = Array.Empty<TeamWorthPoint>();
    public bool HasTeamWorth => TeamWorth.Count > 1;
    /// <summary>The steepest change in the gap, shown as a band on the team graph.</summary>
    public TeamSwing? Swing { get; }
    /// <summary>"Ahead for 62% of the game · the game turned 12:00–15:00: −12k in 3 minutes".</summary>
    public string TeamWorthText { get; } = "";

    private static string TeamLine(IReadOnlyList<TeamWorthPoint> points, TeamSwing? swing)
    {
        static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        // After the first two minutes, when both teams sit at almost nothing.
        var played = points.Where(p => p.At >= TimeSpan.FromMinutes(2)).ToList();
        int ahead = played.Count == 0 ? 0 : (int)Math.Round(100.0 * played.Count(p => p.Gap > 0) / played.Count);
        var line = $"Your team ahead for {ahead}% of the game";
        if (swing is null) return line + " · no big swing";
        int minutes = (int)Math.Round((swing.To - swing.From).TotalMinutes);
        return line + $" · biggest swing {Clock(swing.From)}–{Clock(swing.To)}: " +
               $"{(swing.Change >= 0 ? "+" : "−")}{Format.Count(Math.Abs(swing.Change))} in {minutes} minute{(minutes == 1 ? "" : "s")} " +
               (swing.Change >= 0 ? "for your team" : "for the enemy");
    }

    public long MatchId { get; }
    public string ResultText { get; }
    /// <summary>A Street Brawl game: its card says so (1.0.7).</summary>
    public bool IsStreetBrawl { get; }
    /// <summary>Why this game is not measured against a standard gate (Street Brawl, numbers no standard game has), or null (2.0.1).</summary>
    public string? NotComparable { get; }
    /// <summary>The history row this card shows, for the CSV export.</summary>
    public MatchHistoryEntry Entry { get; }
    public string HeroName { get; }
    public Brush Edge { get; }
    /// <summary>"2 h ago".</summary>
    public string TimeAgo { get; }
    public string DurationText { get; }
    public HeroIcon Hero => _hero;
    public string LevelText { get; }
    /// <summary>"9 / 7 / 9".</summary>
    public string KdaLine { get; }
    public string KdaRatio { get; }
    public string SoulsText { get; }
    /// <summary>"31.2k": the souls beside the K/D/A.</summary>
    public string SoulsShort { get; }
    public int HeroId => _hero.HeroId;
    /// <summary>The chosen rank's average souls on this hero through the match, drawn dashed on the timeline.</summary>
    public IReadOnlyList<NetWorthPoint> Expected { get => _expected; private set => Set(ref _expected, value); }
    /// <summary>"Oracle avg" at the end of that line.</summary>
    public string ExpectedLabel { get => _expectedLabel; private set => Set(ref _expectedLabel, value); }
    /// <summary>"Oracle gate on Haze: 28.6k by 34:12 (836/min) · you 31.2k, +9%".</summary>
    public string GoalText { get => _goalText; private set => Set(ref _goalText, value); }
    /// <summary>You against the gate at the end of the match: +0.09 is 9% ahead.</summary>
    public double? GoalDelta { get => _goalDelta; private set { Set(ref _goalDelta, value); Raise(nameof(PaceShort)); } }
    /// <summary>"+9%" for the games list (2.0); empty without a gate.</summary>
    public string PaceShort => GoalDelta is { } d ? Format.Signed(d) : "";
    /// <summary>"52 min ago · 34:12 · 8 / 3 / 11 · 31.2k souls 913/min · 2nd of 6 in souls · lobby Emissary 4", the picked game's line.</summary>
    public string HeaderLine => string.Join(" · ", new[] { TimeAgo, DurationText, KdaLine, $"{SoulsText} {SpmText}", TeamRankText, BadgeText }.Where(x => !string.IsNullOrEmpty(x)));

    private string _focusText = "";
    private double? _focusHit;
    /// <summary>"✓ Focus hit · 1 death before 10:00" (2.0): this game against your next-game focus; empty without one or a verdict.</summary>
    public string FocusText { get => _focusText; private set => Set(ref _focusText, value); }
    public double? FocusHit { get => _focusHit; private set => Set(ref _focusHit, value); }

    /// <summary>Checks this game against <paramref name="focus"/>; a game that cannot say shows nothing.</summary>
    public void SetFocus(NextFocus? focus)
    {
        var result = focus is null || Detail is null || NotComparable is not null ? null : NextFocusPicker.Judge(focus, NextFocusPicker.Of(Detail, Duration, _cost), Duration);
        FocusText = result?.Hit switch { true => $"✓ Focus hit · {result.Value}", false => $"✗ Focus missed · {result.Value}", _ => "" };
        FocusHit = result?.Hit switch { true => 1, false => -1, _ => null };
    }

    private string _itemTimingText = "";
    private double? _itemTimingGap;
    /// <summary>Your first purchases against the rank's average buy times; empty without them.</summary>
    public IReadOnlyList<ItemTimingResult> TimingResults { get; private set; } = Array.Empty<ItemTimingResult>();
    /// <summary>"Items against Oracle: 0:35 later on average over 9 items".</summary>
    public string ItemTimingText { get => _itemTimingText; private set => Set(ref _itemTimingText, value); }
    public double? ItemTimingGap { get => _itemTimingGap; private set => Set(ref _itemTimingGap, value); }

    /// <summary>Compares this game's purchases with <paramref name="table"/> (the rank's average buy times on this hero); null clears it.</summary>
    public void SetItemTimings(IReadOnlyDictionary<long, ItemTiming>? table, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        TimingResults = table is null || rank.Length == 0 ? Array.Empty<ItemTimingResult>() : ItemTimings.Compare(Purchases.Select(p => p.Item), table);
        foreach (var p in Purchases)
            p.SetTiming(TimingResults.FirstOrDefault(r => r.ItemId == p.Item.ItemId && r.You == p.Item.BoughtAt), rank);
        var gap = ItemTimings.AverageGap(TimingResults);
        ItemTimingGap = rank.Length == 0 ? null : gap?.TotalSeconds;
        ItemTimingText = gap is not { } g ? "" : Math.Abs(g.TotalSeconds) <= ItemTimings.OnTime.TotalSeconds
            ? $"Items against {rank}: on time on average over {TimingResults.Count} items"
            : $"Items against {rank}: {Format.Clock(g.Duration())} {(g > TimeSpan.Zero ? "later" : "earlier")} on average over {TimingResults.Count} items";
        RefreshScore();
    }

    /// <summary>
    /// What to change in this game's build against the rank gate (0.7): items its players buy that you skipped or bought
    /// late, and the ones they rarely buy. From the item timings and stats the page already loads; post-match only.
    /// </summary>
    public void SetBuildReview(IReadOnlyDictionary<long, ItemTiming>? table, IReadOnlyList<ItemBucketStat>? stats, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        BuildSuggestions.Clear();
        BuildResults = table is null || rank.Length == 0 || _buildAssets is null
            ? Array.Empty<BuildSuggestion>()
            : BuildReview.Review(Purchases.Select(p => p.Item), Duration, table, stats, _cost);
        foreach (var s in BuildResults) BuildSuggestions.Add(new BuildSuggestionViewModel(s, _buildAssets!, rank, HeroName));
        BuildTitle = $"BUILD AGAINST {rank.ToUpperInvariant()}";
        Raise(nameof(HasBuild));
        _changeRank = rank;
        RefreshChanges();
    }

    // ---- 2.0: the picked game's tabs, and its top three things to change ----

    /// <summary>The picked game's tabs, in order.</summary>
    private IReadOnlyList<int> _laneOpponents = Array.Empty<int>();
    private string _laneNote = "";
    /// <summary>"Your note on Lady Geist: poke her early" (2.0's Laning tab), from your matchup notes; empty without one.</summary>
    public string LaneNote { get => _laneNote; private set => Set(ref _laneNote, value); }

    /// <summary>Your matchup notes on the heroes you laned against.</summary>
    public void SetLaneNotes(IReadOnlyDictionary<int, string> notes, AssetCatalog assets)
        => LaneNote = string.Join("\n", _laneOpponents.Where(notes.ContainsKey).Select(h => $"Your note on {assets.HeroName(h)}: {notes[h]}"));

    public static readonly IReadOnlyList<TabOption> TabList = new[] { new TabOption("Summary"), new TabOption("Laning"), new TabOption("Fights"), new TabOption("Build") };
    public IReadOnlyList<TabOption> Tabs => TabList;
    private int _tab;
    /// <summary>The tab on screen: 0 Summary, 1 Laning, 2 Fights, 3 Build.</summary>
    public int Tab
    {
        get => _tab;
        set { if (value < 0) return; Set(ref _tab, value); Raise(nameof(OnSummary)); Raise(nameof(OnLaning)); Raise(nameof(OnFights)); Raise(nameof(OnBuild)); }
    }
    public bool OnSummary => _tab == 0;
    public bool OnLaning => _tab == 1;
    public bool OnFights => _tab == 2;
    public bool OnBuild => _tab == 3;

    /// <summary>The four fight numbers as tiles (the Fights tab): damage taken shows its gap uncoloured.</summary>
    public ObservableCollection<TileViewModel> FightTiles { get; } = new();

    private string _changeRank = "";
    /// <summary>One each from build, fights and spending: what this game should have done differently (Summary).</summary>
    public ObservableCollection<ChangeLine> Changes { get; } = new();
    public bool HasChanges => Changes.Count > 0;

    /// <summary>Recomputed whenever the build review, the fight numbers or the deaths change.</summary>
    private void RefreshChanges()
    {
        Changes.Clear();
        if (BuildSuggestions.FirstOrDefault() is { } build) Changes.Add(new ChangeLine("Build", build.Text));
        if (FightResults.Where(f => FightStatsMath.Judged(f.Stat) && f.Delta < -FightStatsMath.Level).OrderBy(f => f.Delta).FirstOrDefault() is { } fight)
            Changes.Add(new ChangeLine("Fights", $"{FightStatsMath.Name(fight.Stat)} {FightStatsMath.FormatRate(fight.Stat, fight.Rate)} against {(_changeRank.Length > 0 ? _changeRank + "'s" : "the gate's")} {FightStatsMath.FormatRate(fight.Stat, fight.ExpectedRate)}."));
        if (DeathResults.Where(d => d.Unspent >= DeathReview.BigStash).OrderByDescending(d => d.Unspent).FirstOrDefault() is { } death)
            Changes.Add(new ChangeLine("Spending", $"Died at {Format.Clock(death.At)} carrying about {death.Unspent:N0} souls unspent: buy before the fight."));
        Raise(nameof(HasChanges));
    }

    private string _abilityText = "";
    /// <summary>"You maxed Flashbang first; at Oracle, maxing Bear Trap first wins 54% over 1,820 games (yours: 49% over 900)" (1.1).</summary>
    public string AbilityText { get => _abilityText; private set => Set(ref _abilityText, value); }
    public AbilityOrderVerdict? AbilityVerdict { get; private set; }

    /// <summary>Sets this game's ability order against the rank's table on this hero; null or no rank clears it.</summary>
    public void SetAbilityOrder(IReadOnlyList<AbilityOrderStat>? orders, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        var points = (Detail?.Purchases ?? Array.Empty<MatchItem>()).OrderBy(p => p.BoughtAt)
            .Where(p => _buildAssets?.Item(p.ItemId) is { Slot: "ability" }).Select(p => p.ItemId);
        AbilityVerdict = orders is null || rank.Length == 0 || _buildAssets is null ? null : AbilityOrderCheck.Check(points, orders);
        AbilityText = AbilityVerdict is not { } v ? ""
            : $"You maxed {Name(v.MaxedFirst)} first; at {rank}, maxing {Name(v.BestFirst)} first wins {Format.Pct(v.Best.WinRate)} over {v.Best.Matches:N0} games" +
              (v.Yours is { } y ? $" (yours: {Format.Pct(y.WinRate)} over {y.Matches:N0})" : " (yours is too rare at this rank to compare)") + ".";
        string Name(long id) => _buildAssets?.Item(id)?.Name ?? "an ability";
    }

    /// <summary>How this game kept to your plan for its hero (0.7); empty without a plan.</summary>
    public void SetPlan(IReadOnlyList<long>? plan)
    {
        PlanCheck = BuildPlans.Check(plan, Purchases.Select(p => p.Item), _cost);
        PlanText = PlanCheck is not { } c ? ""
            : $"Your {HeroName} plan: kept {c.Kept} of {c.Considered} items" +
              (c.OffAt is { } off && _buildAssets is { } a ? $" · off plan at {a.ItemName(off)}" : " · kept to it");
        PlanFollowed = PlanCheck?.Followed;
    }

    private string _planText = "";
    private bool? _planFollowed;
    public PlanCheck? PlanCheck { get; private set; }
    public string PlanText { get => _planText; private set => Set(ref _planText, value); }
    /// <summary>For the plan line's colour: followed, not followed, or no plan.</summary>
    public bool? PlanFollowed { get => _planFollowed; private set => Set(ref _planFollowed, value); }
    /// <summary>"Use this build as my Haze plan".</summary>
    public string UsePlanText => $"Use this build as my {HeroName} plan";
    public bool CanUsePlan => HasDetail && Purchases.Count > 0;

    private AssetCatalog? _buildAssets;
    private string _buildTitle = "";
    /// <summary>The suggestions as computed, for the page's recurring change.</summary>
    public IReadOnlyList<BuildSuggestion> BuildResults { get; private set; } = Array.Empty<BuildSuggestion>();
    public ObservableCollection<BuildSuggestionViewModel> BuildSuggestions { get; } = new();
    public bool HasBuild => BuildSuggestions.Count > 0;
    public string BuildTitle { get => _buildTitle; private set => Set(ref _buildTitle, value); }

    private static Brush DeathColor => Themes.Palette.Bad;
    private static Brush DeathFill => Frozen(Color.FromArgb(0x30, Themes.Palette.BadColor.R, Themes.Palette.BadColor.G, Themes.Palette.BadColor.B));
    private readonly Func<long, int> _cost;
    private string _deathsText = "";
    /// <summary>"4 deaths · dead 1:35 · the Oracle gate gained 2.3k meanwhile"; empty without death times.</summary>
    public string DeathsText { get => _deathsText; private set => Set(ref _deathsText, value); }
    /// <summary>Each death against your purchases (souls unspent) and the gate (souls it gained meanwhile).</summary>
    public IReadOnlyList<DeathResult> DeathResults { get; private set; } = Array.Empty<DeathResult>();
    public ObservableCollection<PhaseChipViewModel> DeathChips { get; } = new();

    private TargetSettings _targets = new();
    /// <summary>This game against your targets; recomputed when the targets or the rank gate change.</summary>
    public IReadOnlyList<TargetCheck> TargetChecks { get; private set; } = Array.Empty<TargetCheck>();
    public ObservableCollection<PhaseChipViewModel> TargetChips { get; } = new();

    public void SetTargets(TargetSettings t)
    {
        _targets = t;
        TargetChips.Clear();
        TargetChecks = t.Any ? Core.History.Targets.Check(t, Souls, Duration, Detail?.DeathTimes, PhaseResults, Detail?.At10) : Array.Empty<TargetCheck>();
        foreach (var c in TargetChecks) TargetChips.Add(PhaseChipViewModel.Target(c, t));
    }

    /// <summary>Reads the deaths against <paramref name="gate"/> (null: no rank picked, unspent souls only).</summary>
    private void SetDeaths(PaceCurve? gate, string rank)
    {
        DeathChips.Clear();
        DeathResults = Detail is { DeathTimes: { } times }
            ? DeathReview.Of(times, Souls, Detail.Purchases ?? Array.Empty<MatchItem>(), _cost, gate)
            : Array.Empty<DeathResult>();
        if (Detail?.DeathTimes is null) { DeathsText = ""; return; }
        var dead = TimeSpan.FromTicks(DeathResults.Sum(d => d.Duration.Ticks));
        DeathsText = DeathResults.Count == 0 ? "No deaths."
            : $"{DeathResults.Count} {(DeathResults.Count == 1 ? "death" : "deaths")} · dead {Format.Clock(dead)}" +
              (gate is not null && rank.Length > 0 ? $" · the {rank} gate gained {Format.Count((int)Math.Round(DeathResults.Sum(d => d.GateGained ?? 0)))} meanwhile" : "");
        foreach (var d in DeathResults) DeathChips.Add(PhaseChipViewModel.Death(d, rank));
        BuildMarkers();
        RefreshChanges();
    }

    /// <summary>"Souls from: troopers 4.7k · jungle 1.9k · kills 2.4k · objectives 2.3k · other 8.2k · 206 lost on death".</summary>
    public string SourcesText { get; } = "";
    /// <summary>This game's souls by source against the gate's rank; empty without one.</summary>
    public IReadOnlyList<SourceResult> SourceResults { get; private set; } = Array.Empty<SourceResult>();
    public ObservableCollection<PhaseChipViewModel> SourceChips { get; } = new();

    /// <summary>Sets this game's sources against <paramref name="rates"/> (the rank's on this hero); null clears them.</summary>
    public void SetSources(SourceRates? rates, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        SourceChips.Clear();
        SourceResults = rank.Length == 0 ? Array.Empty<SourceResult>() : SoulSourceStats.Of(Detail?.Sources, _netWorth, Duration, rates);
        foreach (var r in SourceResults) SourceChips.Add(PhaseChipViewModel.Source(r, rank));
    }

    /// <summary>This game's troopers killed and denies by 10:00 against the gate's rank (1.1); null without one.</summary>
    public LaneAt10Result? At10Result { get; private set; }
    public ObservableCollection<PhaseChipViewModel> At10Chips { get; } = new();

    /// <summary>Sets this game's 10:00 counts against <paramref name="rates"/> (the rank's on this hero); null clears them.</summary>
    public void SetAt10(LaneRates? rates, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        At10Chips.Clear();
        At10Result = rank.Length == 0 || Duration < Core.History.Targets.LaningEnd ? null : LaneAt10.Of(Detail?.At10, rates);
        _scoreAt10 = rank.Length == 0 ? null : rates;
        RefreshScore();
        if (At10Result is not { } r) return;
        At10Chips.Add(PhaseChipViewModel.Count("TROOPERS BY 10:00", r.TrooperKills, r.RankTrooperKills, r.TrooperDelta,
            $"Troopers you killed by 10:00 (the match record's creep kills, which count fewer than its last hits): {r.TrooperKills:0}, {rank} {r.RankTrooperKills:0}"));
        At10Chips.Add(PhaseChipViewModel.Count("DENIES BY 10:00", r.Denies, r.RankDenies, r.DenyDelta,
            $"Denies by 10:00: {r.Denies:0}, {rank} {r.RankDenies:0.#}"));
    }

    /// <summary>This game's fight numbers against the gate's rank (1.1); empty without one.</summary>
    public IReadOnlyList<FightResult> FightResults { get; private set; } = Array.Empty<FightResult>();
    public ObservableCollection<PhaseChipViewModel> FightChips { get; } = new();

    /// <summary>Sets this game's fight numbers against <paramref name="rates"/> (the rank's on this hero); null clears them.</summary>
    public void SetFight(FightRates? rates, string rank)
    {
        if (NotComparable is not null) rank = ""; // no standard rank to compare with (2.0.1)
        FightChips.Clear();
        FightResults = rank.Length == 0 ? Array.Empty<FightResult>() : FightStatsMath.Of(Detail?.Fight, Duration, rates);
        _scoreFight = rank.Length == 0 ? null : rates;
        RefreshScore();
        foreach (var r in FightResults) FightChips.Add(PhaseChipViewModel.Fight(r, rank));
        FightTiles.Clear();
        foreach (var r in FightResults)
            FightTiles.Add(new TileViewModel(FightStatsMath.Name(r.Stat))
            {
                Value = r.Delta is { } d ? Format.Signed(d) : "–",
                Delta = FightStatsMath.Judged(r.Stat) ? r.Delta : null,
                Note = $"you {FightStatsMath.FormatRate(r.Stat, r.Rate)} · {rank} {FightStatsMath.FormatRate(r.Stat, r.ExpectedRate)}" + (FightStatsMath.Judged(r.Stat) ? "" : " · shown, not judged"),
                Tooltip = $"{FightStatsMath.Name(r.Stat)}: {FightStatsMath.Holds(r.Stat)}",
            });
        RefreshChanges();
    }

    /// <summary>Laning, mid and late game against the gate; empty without one.</summary>
    public IReadOnlyList<PhaseResult> PhaseResults { get; private set; } = Array.Empty<PhaseResult>();
    public ObservableCollection<PhaseChipViewModel> PhaseChips { get; } = new();

    /// <summary>While the rank's curve loads: no line yet, and a line saying so.</summary>
    public void SetGoalLoading(string rank)
    {
        Expected = Array.Empty<NetWorthPoint>();
        ExpectedLabel = "";
        GoalDelta = null;
        GoalText = $"Loading the {rank} average for {_hero.Name}…";
    }

    /// <summary>The rank's curve could not be loaded: why, so the cause shows instead of a bare "no average".</summary>
    public void SetGoalError(string rank, string reason)
    {
        SetGoal(null, "");
        GoalText = $"Could not load the {rank} average for {_hero.Name}: {reason}. Pick the rank again to retry.";
    }

    /// <summary>Shows <paramref name="curve"/> (the average of <paramref name="rank"/> on this hero) as the gate; null clears it.</summary>
    public void SetGoal(PaceCurve? curve, string rank)
    {
        if (NotComparable is { } why && rank.Length > 0)
        {
            // No standard gate for it (2.0.1): say why instead of a comparison that means nothing.
            SetGoal(null, "");
            GoalText = $"Not measured against the {rank} gate: {why}.";
            return;
        }
        _scoreGate = rank.Length == 0 ? null : curve;
        SetDeaths(curve, rank);
        PhaseChips.Clear();
        PhaseResults = curve is null || rank.Length == 0 ? Array.Empty<PhaseResult>() : Phases.Of(Souls, Duration, curve);
        foreach (var p in PhaseResults) PhaseChips.Add(new PhaseChipViewModel(p, rank));
        SetTargets(_targets);
        if (curve is null || rank.Length == 0)
        {
            Expected = Array.Empty<NetWorthPoint>();
            ExpectedLabel = "";
            GoalText = rank.Length > 0 ? $"No {rank} average for {_hero.Name} yet." : "";
            GoalDelta = null;
            RefreshScore();
            return;
        }
        Expected = RankGoal.Line(curve, Duration);
        ExpectedLabel = $"{rank} avg";
        int end = Expected[^1].NetWorth;
        double spm = Duration.TotalMinutes > 0 ? end / Duration.TotalMinutes : 0;
        GoalDelta = end > 0 ? (double)_netWorth / end - 1 : null;
        GoalText = $"{rank} gate on {_hero.Name}: {Format.Count(end)} by {DurationText} ({spm:0}/min) · you {SoulsShort}" +
                   (GoalDelta is { } d ? $", {Format.Signed(d)}" : "");
        RefreshScore();
    }

    // ---- 2.0: the game's score against the rank gate ----

    private PaceCurve? _scoreGate;
    private FightRates? _scoreFight;
    private LaneRates? _scoreAt10;
    private GameScoreResult? _score;
    /// <summary>This game's 0–100 against the rank gate on its hero; null without a gate.</summary>
    public GameScoreResult? Score { get => _score; private set { Set(ref _score, value); Raise(nameof(ScoreText)); Raise(nameof(ScoreDelta)); Raise(nameof(ScoreLine)); } }
    /// <summary>"64", or empty without a score.</summary>
    public string ScoreText => _score is { } s ? s.Score.ToString() : "";
    /// <summary>The score as a delta for the shared colours: 12.5 points from 50 is the ±5% where they turn.</summary>
    public double? ScoreDelta => _score is { } s ? (s.Score - 50) / 250.0 : null;
    /// <summary>"Score 64 · strong against Oracle".</summary>
    public string ScoreLine => _score is { } s ? $"Score {s.Score} · {s.Word}" : "";
    /// <summary>Each part of the score as a chip on Summary: its own 0–100, its weight in the tooltip.</summary>
    public ObservableCollection<PhaseChipViewModel> ScoreChips { get; } = new();

    private void RefreshScore()
    {
        Score = NotComparable is null ? GameScore.Of(Detail, Duration, _scoreGate, _cost, _scoreFight, _scoreAt10, ItemTimingGap) : null;
        ScoreChips.Clear();
        foreach (var p in _score?.Parts ?? Array.Empty<ScorePart>())
            ScoreChips.Add(PhaseChipViewModel.ScorePart(p));
    }
    public string SpmText { get; }
    public string LastHitsText { get; }
    /// <summary>"2nd of 6 in souls".</summary>
    public string TeamRankText { get; }
    public string BadgeText { get; }
    public bool HasDetail { get; }
    /// <summary>The detail is not there yet: the API processes a match some minutes after it ends.</summary>
    public bool Pending => !HasDetail;
    public ObservableCollection<ItemChipViewModel> Items { get; } = new();
    public ObservableCollection<PlayerLineViewModel> Team { get; } = new();
    public ObservableCollection<PlayerLineViewModel> Enemies { get; } = new();
    public ObservableCollection<PurchaseViewModel> Purchases { get; } = new();
    public IReadOnlyList<NetWorthPoint> Souls { get; }
    public TimeSpan Duration { get; }
    public bool HasTimeline => Souls.Count > 1 || Purchases.Count > 0;
    public IReadOnlyList<TimelineMarker> Markers { get => _markers; private set => Set(ref _markers, value); }
    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    /// <summary>The processed lobby, for whether a counter item was bought; null while pending.</summary>
    public MatchDetail? Detail { get; }
    /// <summary>One row per enemy hero; their counter items load when the game is first opened.</summary>
    public ObservableCollection<CounterRowViewModel> Counters { get; } = new();
    public bool HasCounters => Counters.Count > 0;
    public bool CountersRequested { get; set; }

    public bool RefreshIcons(ItemIcons icons)
    {
        bool waiting = _hero.Refresh(icons);
        bool changed = false;
        foreach (var i in Items) waiting |= i.Refresh(icons);
        foreach (var p in Purchases)
        {
            bool had = p.Chip.Icon is not null;
            waiting |= p.Chip.Refresh(icons);
            changed |= !had && p.Chip.Icon is not null;
        }
        if (changed) BuildMarkers();
        return waiting;
    }

    private readonly IReadOnlyList<TimeSpan> _marks;
    private static readonly Brush MarkColor = Frozen(Color.FromRgb(0xE8, 0xB0, 0x4B)), MarkFill = Frozen(Color.FromArgb(0x40, 0xE8, 0xB0, 0x4B));

    /// <summary>"Your mark at 14:20: 9.2k souls, 610 a minute over the 2 minutes before": a mark's tooltip, from the soul timeline.</summary>
    private string MarkTip(TimeSpan at)
    {
        int now = HistoryMath.SoulsAt(Souls, at) ?? 0;
        var from = at - TimeSpan.FromMinutes(2) < TimeSpan.Zero ? TimeSpan.Zero : at - TimeSpan.FromMinutes(2);
        double minutes = (at - from).TotalMinutes;
        string rate = minutes > 0 ? $", {(now - (HistoryMath.SoulsAt(Souls, from) ?? 0)) / minutes:0} a minute over the {minutes:0.#} min before" : "";
        return $"{Format.Clock(at)}  your mark: {Format.Count(now)} souls{rate}";
    }

    private void BuildMarkers()
        => Markers = _marks.Where(m => m <= Duration).Select(m => new TimelineMarker(m, HistoryMath.SoulsAt(Souls, m) ?? 0, "★", MarkColor, MarkFill, null, MarkTip(m)))
            .Concat(Purchases.Select(p => new TimelineMarker(p.At, HistoryMath.SoulsAt(Souls, p.At) ?? 0, p.Chip.Initial, p.Chip.Color, p.Chip.Fill,
                p.Chip.Icon, $"{p.TimeText}  {p.Chip.Name}" + (p.Chip.Cost > 0 ? $" ({p.Chip.Cost:N0})" : "") + (p.Sold ? $" · {p.SoldText}" : ""))))
            // Deaths as red crosses on the line, among the purchases by time.
            .Concat(DeathResults.Select(d => new TimelineMarker(d.At, HistoryMath.SoulsAt(Souls, d.At) ?? 0, "✕", DeathColor, DeathFill, null,
                $"{Format.Clock(d.At)}  died, dead {d.Duration.TotalSeconds:0} s" + (d.Unspent is { } u ? $" · ~{Format.Count(u)} unspent" : ""))))
            .OrderBy(m => m.At).ToList();

    private static PlayerLineViewModel Line(HistoryPlayer p, AssetCatalog assets)
        => new(assets.HeroName(p.HeroId), $"{p.Kills}/{p.Deaths}/{p.Assists}", $"{p.NetWorth:N0} souls", p.IsMe);

    public static string Ago(TimeSpan t) => t.TotalMinutes < 60 ? $"{Math.Max(1, (int)t.TotalMinutes)} min ago"
        : t.TotalHours < 24 ? $"{(int)t.TotalHours} h ago"
        : (int)t.TotalDays == 1 ? "1 day ago" : $"{(int)t.TotalDays} days ago";

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

/// <summary>
/// A match you just played that the API has not stored yet: hero, when, roughly how long (from the console log, so
/// counting the loading screen), and why there is nothing more yet. It becomes a full card once the API has it.
/// </summary>
public sealed class ProcessingCardViewModel
{
    public ProcessingCardViewModel(PlayedMatch p, AssetCatalog assets, DateTimeOffset now)
    {
        MatchId = p.MatchId;
        Hero = new HeroIcon(p.HeroId ?? 0, p.HeroId is { } h ? assets.HeroName(h) : "Unknown hero");
        TimeAgo = p.Added ? "added " + GameCardViewModel.Ago(now - p.EndedAt) : GameCardViewModel.Ago(now - p.EndedAt);
        DurationText = p.Added ? "by id" : $"~{Format.Clock(p.EndedAt - p.StartedAt)}";
        Note = p.Added
            ? "Added by id: deadlock-api was asked to fetch it from Valve (and will be again in an hour). It becomes a game here once deadlock-api has it, if you were in it."
            : now - p.EndedAt < TimeSpan.FromHours(4)
            ? "deadlock-api has not stored this match yet. To hurry it: open the match in Deadlock's in-game match history, then Send my matches to deadlock-api."
            : "deadlock-api has not stored this match yet. Open it in Deadlock's in-game match history, then Send my matches to deadlock-api; without that it may never come.";
    }
    public long MatchId { get; }
    public HeroIcon Hero { get; }
    public string TimeAgo { get; }
    public string DurationText { get; }
    public string Note { get; }
    public string MatchText => $"match {MatchId}";
}

public sealed class HeroIcon : IconViewModel
{
    public HeroIcon(int heroId, string name) { HeroId = heroId; Name = name; }
    public int HeroId { get; }
    public string Name { get; }
    public override string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public bool Refresh(ItemIcons icons) { Icon ??= icons.GetHero(HeroId); return Icon is null && icons.Enabled; }
}

/// <summary>One phase of one game on its card: "MID GAME −9%", coloured by how it went.</summary>
public sealed class PhaseChipViewModel
{
    public PhaseChipViewModel(PhaseResult p, string rank)
    {
        Label = Phases.Name(p.Phase).ToUpperInvariant();
        Delta = p.Delta;
        Value = p.Delta is { } d ? Format.Signed(d) : "–";
        Tooltip = $"{Phases.Name(p.Phase)} ({Format.Clock(p.From)}–{Format.Clock(p.To)}): you {p.Spm:0}/min, {rank} {p.ExpectedSpm:0}/min · " +
                  $"{Format.SignedCount((int)Math.Round(p.Gained - p.Expected))} souls";
    }
    private PhaseChipViewModel(string label, double? delta, string tooltip)
    {
        Label = label;
        Delta = delta;
        Value = delta is { } d ? Format.Signed(d) : "–";
        Tooltip = tooltip;
    }

    private PhaseChipViewModel(string label, string value, double? delta, string tooltip)
    {
        Label = label;
        Value = value;
        Delta = delta;
        Tooltip = tooltip;
    }

    /// <summary>A target in one game: green when hit, red when missed, plain when it could not be checked.</summary>
    public static PhaseChipViewModel Target(TargetCheck c, TargetSettings t) => new(
        Core.History.Targets.Short(c.Kind, t), (c.Hit switch { true => "✓ ", false => "✗ ", _ => "" }) + c.Value,
        c.Hit switch { true => 1, false => -1, _ => null },
        Core.History.Targets.Describe(c.Kind, t) + c.Hit switch
        {
            true => ": hit", false => ": missed",
            _ => c.Kind switch
            {
                TargetKind.Phase => ": pick a rank gate to check it",
                TargetKind.LaningTroopers => ": this game does not reach 10:00 or has no trooper counts",
                _ => ": this game does not reach 10:00 or has no timeline",
            },
        });

    /// <summary>A death: when, and the souls carried unspent; red when they would have bought a big item.</summary>
    public static PhaseChipViewModel Death(DeathResult d, string rank) => new(
        Format.Clock(d.At), d.Unspent is { } u ? $"~{Format.Count(u)} unspent" : $"{d.Duration.TotalSeconds:0} s",
        d.Unspent >= DeathReview.BigStash ? -1 : null,
        $"Died at {Format.Clock(d.At)}, dead {d.Duration.TotalSeconds:0} s" +
        (d.Unspent is { } x ? $" · about {x:N0} souls unspent (net worth then, less the items held)" : "") +
        (d.GateGained is { } g && rank.Length > 0 ? $" · the {rank} gate gained {g:N0} meanwhile" : ""));

    /// <summary>A source in one game against the rank, in the same chip.</summary>
    public static PhaseChipViewModel Source(SourceResult r, string rank) => new(
        SoulSourceStats.Name(r.Source).ToUpperInvariant(), r.Delta,
        $"{SoulSourceStats.Name(r.Source)} ({SoulSourceStats.Holds(r.Source)}): you {r.Spm:0}/min, {rank} {r.ExpectedSpm:0}/min · " +
        $"{Format.SignedCount((int)Math.Round(r.Gained - r.Expected))} souls");

    /// <summary>A part of a game's score: "LANING 72", coloured by how far from 50, its weight and measure in the tooltip.</summary>
    public static PhaseChipViewModel ScorePart(ScorePart p) => new(
        p.Name.ToUpperInvariant(), p.Score.ToString(), (p.Score - 50) / 250.0,
        $"{p.Name}: {p.Score} of 100 ({p.Detail}), {p.Weight * 100:0}% of the score");

    /// <summary>A count against the rank's: "38 · −7%".</summary>
    public static PhaseChipViewModel Count(string label, double mine, double rank, double? delta, string tooltip)
        => new(label, $"{mine:0} · {(delta is { } d ? Format.Signed(d) : "–")}", delta, tooltip);

    /// <summary>A fight number in one game against the rank; damage taken shows its gap uncoloured.</summary>
    public static PhaseChipViewModel Fight(FightResult r, string rank) => new(
        FightStatsMath.Name(r.Stat).ToUpperInvariant(),
        r.Delta is { } d ? Format.Signed(d) : "–",
        FightStatsMath.Judged(r.Stat) ? r.Delta : null,
        $"{FightStatsMath.Name(r.Stat)} ({FightStatsMath.Holds(r.Stat)}): you {FightStatsMath.FormatRate(r.Stat, r.Rate)}, {rank} {FightStatsMath.FormatRate(r.Stat, r.ExpectedRate)}");

    public string Label { get; }
    public string Value { get; }
    public double? Delta { get; }
    public string Tooltip { get; }
}

/// <summary>One phase over the page's games, for the phases card; the weakest one is outlined.</summary>
public sealed class PhaseCardViewModel
{
    public PhaseCardViewModel(PhaseTotal t, string rank, bool weakest)
    {
        Name = Phases.Name(t.Phase).ToUpperInvariant();
        Span = Phases.Span(t.Phase);
        Delta = t.Delta;
        DeltaText = t.Delta is { } d ? Format.Signed(d) : "–";
        Rates = $"you {t.Spm:0}/min · {rank} {t.ExpectedSpm:0}/min";
        int perGame = (int)Math.Round(t.ShortfallPerGame);
        Souls = perGame > 0 ? $"{Format.Count(perGame)} souls a game behind" : $"{Format.Count(-perGame)} souls a game ahead";
        Games = $"{t.Games} {(t.Games == 1 ? "game" : "games")}";
        IsWeakest = weakest;
    }
    private PhaseCardViewModel(string name, string span, double? delta, string rates, double shortfallPerGame, int games, bool weakest, string? tooltip,
                               string? deltaText = null, string? souls = null)
    {
        Name = name;
        Span = span;
        Delta = delta;
        DeltaText = deltaText ?? (delta is { } d ? Format.Signed(d) : "–");
        Rates = rates;
        int perGame = (int)Math.Round(shortfallPerGame);
        Souls = souls ?? (perGame > 0 ? $"{Format.Count(perGame)} souls a game behind" : $"{Format.Count(-perGame)} souls a game ahead");
        Games = $"{games} {(games == 1 ? "game" : "games")}";
        IsWeakest = weakest;
        Tooltip = tooltip;
    }

    private PhaseCardViewModel(string name, string big, string line1, string line2, string line3, bool outlined)
    {
        Name = name;
        Span = "";
        DeltaText = big;
        Rates = line1;
        Souls = line2;
        Games = line3;
        IsWeakest = outlined;
    }

    /// <summary>A plain figure in the same card (no delta colour): the deaths card's tiles.</summary>
    public static PhaseCardViewModel Stat(string name, string big, string line1, string line2, string line3, bool outlined)
        => new(name, big, line1, line2, line3, outlined);

    /// <summary>A source over the page's games, in the same card; the costliest is outlined.</summary>
    public static PhaseCardViewModel Source(SourceTotal t, string rank, bool costliest) => new(
        // Two lines: five cards in a row are too narrow for both rates on one, which broke after the slash.
        SoulSourceStats.Name(t.Source).ToUpperInvariant(), "", t.Delta, $"you {t.Spm:0}/min\n{rank} {t.ExpectedSpm:0}/min",
        t.ShortfallPerGame, t.Games, costliest, $"{SoulSourceStats.Name(t.Source)}: {SoulSourceStats.Holds(t.Source)}");

    /// <summary>A fight number over the page's games, in the same card; the weakest is outlined, damage taken never coloured.</summary>
    public static PhaseCardViewModel Fight(FightTotal t, string rank, bool weakest) => new(
        FightStatsMath.Name(t.Stat).ToUpperInvariant(), "", FightStatsMath.Judged(t.Stat) ? t.Delta : null,
        $"you {FightStatsMath.FormatRate(t.Stat, t.Rate)}\n{rank} {FightStatsMath.FormatRate(t.Stat, t.ExpectedRate)}",
        0, t.Games, weakest, $"{FightStatsMath.Name(t.Stat)}: {FightStatsMath.Holds(t.Stat)}",
        deltaText: t.Delta is { } d ? Format.Signed(d) : "–",
        souls: t.Stat == FightStat.DamageTaken ? "shown, not judged" : "");

    public string Name { get; }
    public string Span { get; }
    public double? Delta { get; }
    public string DeltaText { get; }
    public string Rates { get; }
    public string Souls { get; }
    public string Games { get; }
    public bool IsWeakest { get; }
    public string? Tooltip { get; }
}

/// <summary>One target over the page: what it is, how often it was hit, and a dot per game (newest first).</summary>
public sealed class TargetRowViewModel
{
    private static Brush Hit => Themes.Palette.Good;
    private static Brush Miss => Themes.Palette.Bad;
    private static readonly Brush Unknown = Frozen(Color.FromRgb(0x3A, 0x43, 0x4E));

    public TargetRowViewModel(TargetRate r, TargetSettings t)
    {
        Name = Targets.Describe(r.Kind, t);
        Rate = r.Rate;
        RateText = r.Games == 0 ? "not checked yet" : $"{r.Hits} of {r.Games} · {Format.Pct(r.Rate!.Value)}";
        Dots = r.Results.Select(x => x switch { true => Hit, false => Miss, _ => Unknown }).ToList();
    }

    public string Name { get; }
    public double? Rate { get; }
    public string RateText { get; }
    public IReadOnlyList<Brush> Dots { get; }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

/// <summary>One written matchup note: "Lady Geist  Poke her early; her lifesteal wins long trades".</summary>
public sealed record NoteRowViewModel(int HeroId, string Hero, string Note);

/// <summary>One build suggestion: the item's square and what to change ("Spirit Shielding: skipped · Oracle buys it at 15:00, +4.1 points").</summary>
public sealed class BuildSuggestionViewModel
{
    public BuildSuggestionViewModel(ItemChipViewModel chip, string text) { Chip = chip; Text = text; }

    public BuildSuggestionViewModel(BuildSuggestion s, AssetCatalog assets, string rank, string hero)
    {
        Chip = new ItemChipViewModel(s.ItemId, assets);
        string lift = s.Lift is { } l ? $", {(l >= 0 ? "+" : "−")}{Math.Abs(l * 100):0.0} points of win rate" : "";
        Text = s.Kind switch
        {
            BuildAdvice.Skipped => $"{Chip.Name}: skipped · {rank} buys it at {Format.Clock(s.RankAt)} in {(s.Share >= 0.7 ? "most" : "many")} games{lift}",
            BuildAdvice.Late => $"{Chip.Name}: bought at {Format.Clock(s.YouAt!.Value)}, {rank} at {Format.Clock(s.RankAt)} (+{Format.Clock(s.YouAt.Value - s.RankAt)}){lift}",
            _ => $"{Chip.Name}: {rank} rarely buys it on {hero}{lift}",
        };
        Good = s.Kind == BuildAdvice.Rare && s.Lift is > 0;
    }

    public ItemChipViewModel Chip { get; }
    public string Text { get; }
    /// <summary>A rare item that wins more than usual: a find, not a mistake.</summary>
    public bool Good { get; }
}

/// <summary>One build plan on the page: the hero, its items in order and the page's record with and without it.</summary>
public sealed record PlanRowViewModel(int HeroId, string Hero, IReadOnlyList<ItemChipViewModel> Items, string Record);

/// <summary>A tab's label, for the tab strip (it binds Text).</summary>
public sealed record TabOption(string Text);

/// <summary>One of the picked game's things to change: the area and what to do.</summary>
public sealed record ChangeLine(string Area, string Text);
