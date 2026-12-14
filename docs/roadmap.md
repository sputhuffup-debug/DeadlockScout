# Roadmap to 1.0

M0–M6 built the app; this plan takes it to a mostly feature-complete 1.0, through a 0.2 release that checks it on
real matches, a 0.3 that steadies OCR, coaches during the match and does what 1.0 needs ahead of time, a 0.4 for spending, easier OCR setup and your own hero pool, a 0.5 for a steadier setup, your rank ahead and sharing, and a 0.6 to read a match back with your own notes and data, and a 0.7 for post-match coaching: how the game and your lane went, and what to change in your build, then a 0.8 for reading your games by hero and side by side, and a 0.9 that readies 1.0. Each line is one PR. After a merge, the next
unchecked line in the current milestone is the next PR; nobody has to brainstorm. Reorder or cut lines here, in a PR
of their own, when priorities change.

Rules for every line:

- It follows `CLAUDE.md`: VAC-safe (files the game writes, public APIs, screen capture of our own boxes only),
  computed values never stored, every API call cached and rate limited.
- A user-facing line ships with its screenshot from demo data and a line in `docs/features.md` (the README too when it
  is a headline feature).
- Anything the line assumes about the game or the API that no real match or replay has confirmed is marked
  UNVERIFIED in code and listed under "Still open" in `docs/verification/api.md`.
- A milestone is done when its gate passes on a real match, not on a fixture.

## Done

- **M0–M6** (see the build order in `docs/architecture-seed.md`): match detection, scouting, soul meter and
  benchmarks, enemy pace, flags and matchups, build hints, post-match report, ingest, session, OCR.
- **After M6**: demo/live state fix, objective timers, match history with trends, themed window frame and controls,
  rank gate (timeline and overlay), phase report, item timings vs rank, live phase tracker.

## M7 · Laning and macro timers

Everything that tells you *when* to do something during a match.

- [x] Laning timers: jungle first spawns with a 30 s "push now" warning, on a live clock (OCR, else the console
  log's game start, else the broadcast plus a delay). sputhuffup-debug/DeadlockScout#43.
- [x] Verify the timers on a real match. The clock anchor is verified (verification note 21), and a replay's jungle
  confirms all four first spawns (note 38), so the defaults stand unchanged.
- [x] Objective countdowns on the live clock: the mid boss's estimated return and the urn as "in 1:40" countdowns
  (today they are game-clock times), with the same gold lead as the timers.
- [x] Camp respawn timers, only if the replay shows the broadcast carries neutral camps: a camp's clear seen in the
  broadcast starts its respawn countdown (small 1:25, medium 4:50, large 5:35, UNVERIFIED), limited to the camps
  nearest your lane. Logs each observed respawn to verify the intervals. *Oct 31: the replay shows the broadcast
  carries the camps (note 38), so this is buildable. Nov 1: built on the Direct feed. Creatures group into camps by
  where they spawn, a camp's kind comes from its first spawn time, and the cleared camps nearest your hero count down
  in the timers panel with their distance (`camps.*`). Each respawn seen is logged against the setting, and
  ReplayCheck prints them for a replay; the intervals, the camp radius and the distances stay UNVERIFIED until a
  replay or a match checks them ("Still open" in the verification notes).*
- [x] Next item nudge: your usual next big item on this hero (from your history) and when the rank gate's players
  have it ("Headhunter: Oracle has it by 12:07, in 1:40"), from the item timings table fetched between matches.
- [x] Audio cues (opt-in, our own sounds, never the game's): push now, mid boss soon, pace under the gate for a
  minute. One switch per cue in settings.

**Gate:** in one real match, the push-now warnings arrive within 5 s of 30 s before each spawn on the in-game
timer, and the objective countdowns match what the game shows.

## M8 · Settings and first run

`settings.json` now holds over forty options; nobody should need to edit it by hand.

- [x] Settings window: overlay panels on/off, rank gate (rank, Initiate & Seeker), timers (lead, spawns), live feed,
  OCR, hotkeys. Writes `settings.json` through the existing monitor, so every change applies live.
- [x] First-run wizard: finds Steam and the account, adds `-condebug`, checks borderless windowed mode, offers OCR
  calibration, shows the demo lobby so the player knows what to expect.
- [x] Overlay layout presets and a panel size slider. The overlay already scales with the game window (1080p = 1.0)
  and keeps positions per screen shape, so presets are whole layouts rather than per-resolution copies: Full, Laning,
  Minimal and any saved by name, each with its panels, positions and size.
- [x] Diagnostics page: last match's feed, clock source, broadcast delay, API errors and rate-limit waits, and a
  "copy diagnostics" button that leaves out account ids and names. The main window's setup lines moved onto it.

**Gate:** a new player goes from a fresh install to a working overlay in a real match without opening
`settings.json`.

## M9 · Lobby intelligence

What you learn about the other eleven players before laning starts. Deadlock has no draft (heroes are chosen before
the queue and assigned by matchmaking), so this milestone is about the lobby you got, not the one you pick.

- [x] Lane opponent card: your lane opponents' recent form on their hero (last 10 games, record, souls/min against
  their career souls/min on it, which the hero-stats call scouting already makes now carries), from one cached
  match-history call each (only their games on that hero are cached, a day).
- [x] Enemy build tendencies: each enemy's usual big items on their hero (3,200 souls and up, bought in at least half
  of their games over 90 days), shown on the enemy pace board as "next: Boundless Spirit ~34:08" until they buy it.
  One analytics call per enemy (item-stats with account_id), cached a day: 6 a lobby against our 60 a minute.
- [x] Party tags: likely parties as "Team 1".."Team 6" chips next to the names on the scout list and in the main window,
  from each player's public party history (mate-stats with same_party, one cached call each). Asked for by the player.
- [x] Team comparison: rank spread, average games on hero and recent form for both teams in one line each, above the
  scout list and in the main window ("Emissary 2 – Oracle 1 · 84 games on hero · 30 days 41–29, +4% souls/min"). Recent
  form is the record and souls/min on their current heroes over 30 days, from one bulk players/hero-stats call a match
  (the endpoint takes `min_unix_timestamp`), not ten match-history calls each.

**Gate:** in a real lobby, all of it shows within 30 s of the roster arriving, with no 429s in the log.

## M10 · Post-match coaching

Turning finished matches into a short list of things to change.

- [x] Counter items on the scout list (counter notes, part 1; replaces the hero pool advisor: with no draft, advice
  at queue time has nowhere to go). Item counters only, since they are measured, not opinion: "[!] Inhibitor" on an
  enemy when an item wins clearly more for your hero with theirs on the other team (`analytics/item-stats` with
  `enemy_hero_ids`, every rank, last 30 days, the matchup's own shift taken out, ≥300 games and ≥2.5 standard errors).
- [x] Counter notes in match history (part 2): on an opened game, each enemy hero's counter items, marked bought or
  not in that game; over the page's games, the heroes you lose to most (more losses than wins, two games or more),
  with their counter items for the hero you played most against them.
- [x] Soul sources: an opened game lists where its souls came from (troopers with denies, jungle, kills, objectives,
  the rest, and souls lost on death), each against the rank gate; a card pools the page's games and names the source
  that costs the most souls a game. From the metadata's `stats[].gold_*` columns (checked on public matches: about a
  quarter of a player's souls is not itemized, so "other" is large), and for the rank one cached sample of its matches
  per hero and tier (the metadata benchmark's call, now with a 14-day window: without one it times out).
- [x] Death review: on an opened game, each death with the souls you carried unspent (net worth then, less the
  items held; red at 3k or more) and a red cross on the soul timeline, and how many souls the rank gate gained while
  you were dead; a deaths card over the page (deaths and time dead a game, the gate's souls meanwhile, unspent at
  death and how often it was a big item's worth). From `death_details` (`game_time_s`, `death_duration_s`), asked
  for as flat columns in the same bulk call.
- [x] Goals: set targets (souls/min by 10:00, deaths in laning, a phase to fix) in the match history's goals card,
  saved as `targets` in settings; each opened game marks them hit or missed (a game too short, without death times or
  without a rank gate for the phase is left unchecked rather than missed), and the card shows each target's hit
  rate over the page's games (your last 20) with a dot per game and the hardest one named.
- [x] Weekly summary: a "last week" card in the main window, under today's: the last full week (Monday to Sunday) against
  the week before, with games, record and rank change, souls a minute, the phase and the item that improved most, and
  the one thing to work on next week (a goal target missed in most games, then dying with a big stash, then the phase
  that dropped most, then the item that slipped most). Refreshed with the session view, never during a match; the
  games come from the cached history and match details, a new game's detail in one bulk call.

**Gate:** after a real match, the post-match report and the history show soul sources, deaths and goals for it.

## 0.2 · Trustworthy on real matches

A release on the way to 1.0, for the owner's own use (anyone else installs it at their own risk). M7–M10 are done;
0.2 fixes what the first real matches of 0.1.x showed and checks every number the overlay shows against a real match,
so 1.0 is left with the fresh-PC gate and the process hardening. Fixes first, then the checks, then the two small
features.

Fixes from the matches of Oct 31 – Nov 1:

- [x] OCR calibration check: the calibration tool reads each box live and says when a reading does not parse or has
  more characters than the number ("souls box reads 7,689 where 768 fits: draw it tighter"), so misreads are fixed
  where they start. The +449,896% match (verification note 41) read extra digits all game.
- [x] Memory back under the budget: the main window is released when it is closed to the tray and recreated from the
  tray or a hotkey (moved here from After 1.0; the tray's actions move out of it first). The match of Oct 31 peaked
  at 429 MB with OCR on, over the 400 MB budget. Measured with "Memory now" before and after. *Nov 2: `AppShell` holds
  the tray's actions and the other windows; closing the main window releases it, collects once and logs "Main window
  closed to the tray: memory X MB -> Y MB"; Ctrl+Shift+D (`overlay.hotkeyMain`) or the tray builds it again. The
  number on a real match is part of the 0.2 gate.*
- [x] The soul guard's hold runs on real time: held OCR readings are let through after two minutes of the PC's clock,
  never because a reading's own game clock says so. The clock guard already drops misread clocks (note 41); this
  makes the hold safe even if one slips through.
- [x] An update check skipped because a match was live runs a few minutes after the match ends, not six hours later.

Checks on the owner's PC (each closes a "Still open" item or a player check; step by step, with what to send back, in
[verification/checks-0.2.md](verification/checks-0.2.md)):

- [ ] Camp respawn timers: one match's "Camp respawn observed" log lines, or a current-build replay through
  `PatchCheck --replay`, to confirm or correct the intervals, the camp radius and the distance shown.
- [ ] Match ingest: a salt shows up in Steam's cache after opening a match in Deadlock's in-game match history, and
  "Send my matches to deadlock-api" gets the match stored. If Steam's cache never has it, find where the client keeps
  it (files only; no network capture).
- [ ] Steam `content_log.txt` lines for automatic updates turned off and on.
- [ ] An uninstall (the "remove settings" question, nothing left behind), and whether Smart App Control lets an
  installer built on the same PC run.
- [ ] The Direct feed on the current game build: a current replay through `PatchCheck --replay`.

Small features:

- [x] The deadlock-api key encrypted in settings.json with Windows DPAPI (current user), migrated from the plain value
  on first start, so a copied settings file does not carry it.
- [x] A double tap of `` ` `` (or another key, `overlay.doubleTapKey`) hides or shows the whole overlay in game, without
  taking the key from the game (asked for on Nov 2).
- [x] Crate respawn timers next to the camp rows (Midtown crates especially), from the broadcast's breakable props,
  with each observed respawn logged like the camps'.

**Gate:** three real matches on an installed 0.2 with OCR on: no absurd pace numbers, memory under 400 MB, camp
respawns within 10 s of the settings (or the settings corrected), and one match stored through "Send my matches".

## 0.3 · Steadier OCR, coaching in the match, ready for 1.0

Planned on Nov 2, 2026, with 0.2 merged but its checks not yet run. Still for the owner's own use. In order: whatever
0.2's checks turn up, then the OCR reader (the source of the worst numbers so far), the coaching that builds on it,
the small conveniences, and last what 1.0 needs, so M11 is left with the release itself.

Carried over from 0.2:

- [ ] Fix what 0.2's checks and gate find (`docs/verification/checks-0.2.md`): camp and crate intervals, the crate
  radius, memory after the main-window release, the double tap in a real match, anything else they show. One line
  each here as they come in.
- [x] "Teach this box again" in the calibration tool: forgets the selected box's glyphs and soul icon so the next
  steady readings teach them afresh (after a patch changed the HUD font, or a box taught from a bad drawing), instead
  of deleting `glyphs.json`.
- [x] The enemy scoreboard boxes gone from the calibration tool (the owner, Nov 5): nothing read them, the scoreboard
  shows souls only to the thousand ("11k", which OCR read as "lilt"), and the enemy pace board has every enemy's exact
  souls from the broadcast. The tool has two boxes, your souls and the clock; an older settings file's `enemySouls` is
  ignored on load.
- [x] Whether the broadcast counts haunted souls, answered by the next match (verification note 43): readings that
  carried haunted souls (`SoulSample.Haunted`) are compared with the broadcast's net worth both counting them and
  leaving them out (`OcrJumpGuard.HauntedVerdict`), and Diagnostics' "OCR net worth" line names the one that agrees.
- [x] Clock misreads put right (0.2.1 logs: "20:01" for 29:01, "23:36" for 27:36, "6:27" for 6:17): a clock the
  guard refuses is corrected when exactly one of its digits is off from a clock the rule would accept now, the
  nearest to the expected one (`OcrClockGuard.Correct`), so the reading's souls are kept; further off, the reading is
  dropped as before. Corrected readings never teach the glyph reader.
- [x] Diagnostics → **Copy check results**: the lines the check sheet asks for after a match (memory, match ingest,
  glyph reader, OCR net worth and readings, clock corrections, process hardening, last match and performance), each
  named by its check, scrubbed like Copy diagnostics (`Core/Diagnostics/CheckResults`).
- [x] A box that stops reading mid-match is said at once: when the souls count or the clock reads nothing for 45 s
  while the game is in front (`OcrReadWatch`), the tray names the box once a match, and a click opens the calibration
  tool, instead of it showing only in Diagnostics after the match.
- [x] Haunted souls at risk (the owner, Nov 4): from `coaching.hauntedSouls` (1,000) haunted souls, the unspent-souls
  line adds "1.1k of it haunted, lost if you die", or warns on its own below the unspent threshold; read by OCR
  (`SoulSample.Haunted`), so only with OCR on.
- [x] Souls lost at a death and a spending recap (the owner, Nov 4): `SoulsRecap` reads the match's soul samples. A
  death that takes haunted souls (the haunted line gone and unspent souls down by about as much; secured ones leave
  them where they were) shows in the pace strip for 30 s ("Died at 14:20: lost 1,051 haunted souls"), and the last
  match's card adds the time spent on `coaching.unspentSouls`+ unspent souls, its longest stretch, and the haunted
  souls deaths took.
- [x] What OCR reads, shown, and the soul icon skipped (the owner, Nov 4): the calibration tool's preview of the souls
  box outlines the count it reads (blue), the soul icon it skips (grey) and the haunted line (red) (`SoulsLine.Outline`).
  The icon is learned, not guessed: a glyph left of the number in three readings whose text left it out (and that is
  no known digit) becomes the set's `Icon`, saved in `glyphs.json` and cut off before every read, glyphs and Windows OCR
  alike.
- [x] One glyph set per box (the owner, Nov 4): the clock and the souls count use different fonts, so one set mixed
  them. `GlyphBook` keeps a set for each (`glyphs.json` version 2; a version 1 file is dropped and both relearn), the
  OCR source names the box it reads (`OcrField`), and the souls count also learns during a match from readings that
  passed the clock guard and moved plausibly, only while its set still misses a character.
- [x] The souls box with haunted souls (verification note 43): the HUD moves the count up and adds a smaller "HAUNTED
  SOULS" line under it, and the "SOULS" label beside the count read as "501". `SoulsLine` keeps only the line with the
  tallest characters, cut to its full-height ones, before the souls box is read; the box is drawn to cover both
  positions (troubleshooting page, check 5). Haunted souls (unsecured: spendable, lost at a death) are read from the
  line under the count by Windows OCR, outside the glyph reader's statistics, and added to your unspent souls.
- [x] OCR pace counted unspent souls (verification note 42): the HUD's counter is the souls you have not spent, so
  every reading now goes to the meter as net worth, the counter plus the cost of the items the broadcast says you
  hold plus the purchases seen on the HUD since (item prices change only with a patch, so a purchase is a drop of
  about one price, read twice). The soul guard compares the counter with the broadcast's unspent souls, so a purchase
  no longer locks it out until you earn the souls back. Diagnostics' "OCR net worth" line gives the agreement with
  the broadcast.

Steadier OCR (moved here from After 1.0):

- [x] Our own HUD glyph reader in place of Windows OCR for the souls count and the clock: they use one fixed font, so
  a few KB of glyph templates (0–9, `:`, `.`, `,`, `k`) matched against each box read them with no OCR engine loaded.
  The templates are learned once in the calibration tool (Windows OCR labels the glyphs, then unloads) and kept in
  local app data; a box whose reads stop matching asks for a recalibration (a patch changed the HUD font). Windows OCR
  stays as the fallback. Behind the existing `IOcrEngine` seam; reads tested on
  Linux from synthetic frames. Measured: misreads per match against 0.2's, and "Memory now" with the OCR engine
  never loaded. *Nov 2: `GlyphSegmenter`, `GlyphSet` and `GlyphOcrEngine` in the Ocr project; the calibration tool
  teaches it from each steady reading of the souls or clock box and saves `glyphs.json` when it closes. Windows OCR
  does not unload within a run once the tool has used it; from the next start it loads only if a box falls back. On
  the synthetic font a glyph is about 0.01 from its own template at any size and 0.14 or more from any other; the
  real HUD's numbers, and the misread and memory measures, come with 0.3's gate.*

Coaching in the match (chosen Nov 2; only data the app already has, never where enemies are):

- [x] Unspent souls: over `coaching.unspentSouls` (3,000) the pace strip says "3.4k unspent: spend before you fight".
  *Nov 3: the HUD counter is unspent souls (note 42), so with OCR on this is the reading itself, live; without OCR,
  the broadcast's net worth less the items held, as every soul sample now carries it (`SoulSample.Unspent`), named
  with its game time since it is late. Settings → Overlay sets the threshold; 0 turns it off. Not while spectating.*
- [x] Team souls lead: one line with both teams' total souls from the broadcast and the gap's trend over the last
  three minutes ("Sapphire +4.2k, closing"), so a fight or an objective that swung the game shows. Delayed like
  everything from the broadcast, and labelled with its game time.
- [x] Pace to the next item: the next-item nudge gains a countdown at your current souls per minute ("Fortitude in
  ~1:40 at this pace · Oracle buys it at 16:30"), from the souls you have now, the item's price and your live rate.
  *Nov 2: done as net worth against net worth instead, so it waits on nothing: the time until your souls reach the
  rank curve's souls at the rank's buy time, at your two-minute rate ("Next: Fortitude ~2:10 at your pace · Oracle
  16:30", one line, since the overlay's right column clips what overflows). The souls-and-price
  version needs the unspent-souls check below.*
- [x] Your goals, live: the targets set in the match history (laning pace by 10:00, at most so many laning deaths, a
  phase to fix) checked during the match ("on track for 420 spm by 10:00", "one laning death left"), shown in the
  pace strip's phase row and hidden once the phase is over.

Small conveniences:

- [x] A "what's new" balloon after an update, linking the release notes (moved here from After 1.0).
- [x] Starting the app again while it runs opens the running one's main window, instead of exiting silently.
- [x] Back up and restore settings and the overlay layout to a file (Settings → Back up / Restore). The API key is
  left out, since it is encrypted for this Windows account and would not decrypt anywhere else. *Nov 3:
  `Core/Settings/SettingsBackup` writes a `.dsbackup.json` (kind, format, app version, when, the settings); a restore
  migrates it like settings.json and keeps this PC's key and Steam and Deadlock folders; a newer format is refused.*

Ready for 1.0:

- [x] Process hardening (moved here from M11, where the owner shelved it on Nov 1): at start-up, Windows' image-load
  and extension-point mitigations (system DLLs from System32 first, no DLLs from network shares or low-integrity
  files, no AppInit DLLs, global hooks or Winsock layered providers in our process); a process DACL that refuses
  other processes' memory writes and remote threads; the downloaded update held open, unwritable, from its hash check
  until the installer has started. Decide then whether to offer a per-machine install under Program Files.
  *Nov 3: `App/Interop/ProcessHardening` at start-up (DLL search limited to the app folder and System32 too), each
  step on its own and logged, Diagnostics' "Process hardening" line, `security.hardenProcess` to turn it off; the
  access list (`Core/Security/ProcessDacl`) also refuses memory reads, so the API key in memory is out of other
  programs' reach. The screenshot run applies it as well, so the Windows runner shows it holds and the windows still
  render. Per-machine install: decided by the owner on Nov 3, per-user only, never a system install (no
  administrator prompt for installs or updates; what Program Files would guard against, another program running as
  you replacing the app's files, could just as well change your shortcuts or startup entries).*
- [ ] A dry run of 1.0's gate on a fresh Windows install (a virtual machine is enough): install, first-run wizard,
  one match, update to a later build. Whatever it finds is fixed here, so M11 is only the release.

**Gate:** three real matches on an installed 0.3 with the glyph reader on: fewer misreads than 0.2's matches and no
absurd pace numbers, every coaching line seen at least once and none wrong when checked against the post-match report,
and the fresh-install dry run passed.

## 0.4 · Spending, easier OCR setup and your own pool

Chosen by the owner on Nov 5, 2026, while 0.3's checks wait on a match. Two lines for the match, three for between
matches (enemy item spikes and a lane phase summary were also picked, then dropped the same day: the power-spike
alerts and the live phase chips, sparkline legend and post-match lane line already do them; patch changes for you was
dropped too, since the app already rebuilds its benchmarks on each game build and the assets carry only names and
prices, which a patch rarely changes). Each uses only what the
app already reads: your own two OCR boxes, the delayed public broadcast, public match records and the assets
endpoints. In order:

In the match:

- [x] Affordable now: when the next-item nudge's item costs no more than your unspent souls (OCR, live), the nudge
  says so ("Fortitude 3,200: affordable now"), so a trip to the shop is not put off. Without OCR, from the
  broadcast's unspent souls and labelled with its game time; never while spectating. *Nov 5: `NextItem.Affordable`
  reads the newest soul sample's `Unspent` (haunted souls included); the nudge turns green and the overlay
  screenshot's demo shows it.*
- [x] OCR box presets: the calibration tool offers the souls and clock boxes for the game window's aspect ratio (16:9,
  16:10, 21:9), so the first setup is one click and a look at the preview instead of
  drawing two boxes. The boxes stay yours to move; a preset never overwrites a box already drawn. The 16:9 boxes come
  from the owner's calibrated ones (fractions of the window, nothing private); the other ratios are derived from how
  the HUD anchors to the screen's centre and bottom, marked UNVERIFIED until a match at that ratio confirms them.
  *Nov 5: `Ocr/HudPresets` from the owner's boxes at 2560×1440; other ratios keep the souls count's pixels from the
  left edge and the clock's from the centre, scaled by height, and the button says "estimated" for them.
  `RegionCalibration.FillFrom` fills only boxes not drawn yet.*

Between matches:

- [x] Hero pool by pace: the session view's hero pool (most played, win rate against the meta at your rank) gains each
  hero's souls per minute over your recent games on it against the rank gate, and its trend, so the heroes holding you
  back show even when their win rate looks fine. From the match history the app already keeps. *Nov 5:
  `SessionMath.Pace`: the last ten games of 10 minutes or more on the hero, each one's net worth over the gate curve's
  at its length; trend is the newer half against the older half, "steady" within 3%. The analytics provider's curves,
  one cached pass per bracket, so no new call.*
- [x] Tilt check: the session view's break nudge (three losses in a row, `session.lossStreakNudge`) also notices pace
  under the rank gate three games running, and is said once a session as a tray message between matches, never during
  one, instead of only in the session view. *Nov 5: `SessionMath.PaceNudge` over `RecentVersusGate` (the gate curves
  the hero pool already loads); `session.paceSlideNudge` (3, 0 off) and `session.nudgeInTray` in Settings → Session;
  the tray says it from `SessionRefreshService`, which never runs during a match.*
- [x] Teammate record: your record and average souls per minute with the players you queue with most (the party tags
  find them), from public match records; names only from those records, never kept beyond the cache. *Nov 5:
  `mate-stats?same_party=true` with its `matches` list, joined to your match history for the pace; names from
  `players/steam` (stored profiles, never a refresh; only the display name is kept, cached a week; UNVERIFIED until
  seen live, `docs/verification/api.md`). `session.teammates` (3, 0 off) in Settings → Session.*

**Gate:** two real matches on an installed 0.4: the affordable line seen at least once and right when checked against
the HUD, a first OCR setup from a preset, and the between-match cards checked against the match history.

## 0.5 · Steadier setup, your rank ahead, and sharing

Chosen by the owner on Nov 5, 2026, from ideas checked against the features page first. Two lines for the overlay
and its setup, three for between matches, and one that works toward 1.0's open checks. Same rules as before: only
your own OCR boxes, the delayed public broadcast, public match records and the assets endpoints. In order:

The overlay and its setup:

- [x] Boxes follow the window: when the game's client area changes size or shape (a new monitor, a resolution change,
  windowed to borderless), the OCR boxes are carried over the way `HudPresets` places them (the souls count's pixels
  from the left edge, the clock's from the centre, scaled by height) instead of reading the wrong spot, and the tray
  says so once ("OCR boxes moved for 3440×1440: check them in the calibration tool"). The window size the boxes were
  drawn on is saved with them; boxes from before this have none and are left alone. *Nov 5: `Ocr/HudCarry` (the
  presets now use it too), `HudRegions.DrawnOn` saved by the calibration tool, `SettingsHudRegionMap` carries live
  from the game window's client size and raises `Carried` once per shape for the tray. UNVERIFIED beyond 16:9.*
- [x] Colour-blind colours: `overlay.palette` (normal, or blue/orange) swaps the green/red of ahead/behind and good/bad
  everywhere the overlay and the main window colour a number (pace delta, gate, phase chips, the affordable line,
  coaching lines), from one set of theme brushes so nothing is missed. Settings → Overlay; a screenshot of each.
  *Nov 5: `App/Themes/Palette` (Okabe–Ito blue #56B4E9 and orange), applied at start-up before any window is
  built, so it takes effect from the next start; every hard-coded green and red now reads from it.*

Between matches:

- [x] Rank forecast: from the ranked badge and its change in your match history, the session view says where your last
  20 ranked games point ("at this rate, Emissary 4 in about 9 games", or "holding steady at Emissary 3"), only with enough
  ranked games to say it, and never as a promise. A computed value, never stored. *Nov 5: `Session/RankForecast`, a
  least-squares line through the badges on `HistoryMath.BadgeIndex`'s ladder; from 8 ranked games, steady under one
  subrank over the window or beyond 40 games.*
- [x] History filters: the match history window filters its games by hero, ranked only, or games with one of the
  friends from the teammate record, and its header (win rate, KDA, trends, the soul timeline's choice) is recomputed
  for the filtered games. The filter is a view; nothing is fetched again. *Nov 5: `History/HistoryFilter` rebuilds the
  page (cards, summary, trend rows) from the kept games; the friend filter uses the match ids `mate-stats` lists for
  each friend of the teammate record (`TeammateRow.MatchIds`); games still processing show only without a filter.*
- [x] Share card: **Copy as image** on the last match's report puts a picture of it on the clipboard (result, hero,
  K/D/A, souls per minute, pace at 10/20/30 and the phases against the gate) to paste into Discord. Only your own
  numbers: no other player's name, account id or rank, and no game art. *Nov 5: `App/Services/ShareCard` draws the
  card from the report's lines (never its footer, which holds the match id and start time) at twice its size.*

Toward 1.0:

- [x] Close what code can of the API's "Still open" list (`docs/verification/api.md`) without the owner's PC: probe from
  the cloud session what a public endpoint can answer (the names endpoint's shape, without anyone's real account),
  and for each item left make the app or ReplayCheck print the exact line the owner's check needs, so each one is a
  copy and paste. M11's first line then only waits on those pastes. *Nov 5: the names endpoint's shape checked live
  (note 44) and closed; Copy check results now carries the content log lines (check 3) and the respawns seen (check
  7). Left for the owner's PC: those two pastes, the Direct feed on a current replay, and the self-hosted feed's
  latency (kept open on purpose).*

**Gate:** two real matches on an installed 0.5: the boxes still read after the game window is resized, the
colour-blind palette checked on the overlay, the forecast and the filters checked against the match history, and a
share card pasted into Discord showing no one else's name.

Overlay editing (asked for by the owner on Nov 5, 2026, after 0.5's lines were done, and shipped in 0.5.0 too):

- [x] A hotkey for the overlay preview: `overlay.hotkeyPreview` (Ctrl+Shift+P) turns the preview (the layout editor) on
  or off like the main window's Preview overlay button, from the game too. Settings → Overlay.
- [x] Each panel's own size: in the preview, each movable panel can be scaled on its own (on top of the overall panel
  size), saved per panel with its position, so a big pace strip and a small timers panel can sit side by side.
  *Nov 5: the mouse wheel over a panel in the preview, 5% a notch (50–200%), `overlay.panelScales` by panel name
  (any screen shape), kept in layout presets; the columns widen with their largest panel so nothing is clipped.*

## 0.6 · Read a match back, your own notes, your own data

Chosen by the owner on Nov 6, 2026 (one line in their own words), from ideas checked against the features page first.
Same rules as before: your own OCR boxes, the delayed public broadcast, public match records and the assets endpoints;
names stay on screen only where they already were. In order:

- [x] Net worth at any moment: on an opened game's soul timeline in the match history, a click (or hover) at a time
  shows every player's net worth at that moment, by hero and team, with the gap between the teams, read from the match
  record's per-player net worth series (kept with the game's details from now on; a game cached before this shows it
  once its details are loaded again). *Nov 6: `HistoryPlayer.Series` from the bulk call the history already makes,
  `HistoryMath.Moment` over `SoulsAt`; the detail cache key moved to `md5:` so every cached game is fetched once more;
  `SoulTimeline.PickedTime` draws the line.*
- [x] Mark a moment: a hotkey (`overlay.hotkeyMark`, Ctrl+Shift+M) marks the current game time during a match; the
  game's soul timeline shows each mark with your souls and pace there, so a bad fight or a good push is found again.
  Kept in local app data with the match id, never sent anywhere. *Nov 6: `Core/History/MomentMarks` (5 s apart, 50 a
  match, 200 matches), `App/Services/MarkStore` (`marks.json`), a gold star on the timeline; not while spectating.*
- [x] Panel opacity: `overlay.panelOpacity` (how see-through the panels' backgrounds are; text stays solid), in
  Settings → Overlay and on the preview bar. *Nov 6: 20–100% in 5% steps (85% as before), the panels' own `Background`
  set from the theme's panel colour, live from either slider.*
- [x] Export to CSV: the match history's **Export** writes the games shown (filters apply) to a CSV for a spreadsheet:
  date, hero, result, K/D/A, souls, souls per minute, pace against the gate, rank. Your own numbers only. *Nov 6:
  `Core/History/HistoryCsv` (invariant numbers, quoted text, UTF-8 with a byte order mark for Excel), the Export
  button beside Send in the match history.*
- [x] Matchup notes: your own notes per enemy hero ("Haze: Debuff Remover, don't fight at 6"), written in the match
  history's **Matchup notes** card, shown on the lane card when you face that hero. Kept in settings.json
  (`matchupNotes`, local app data, in settings backups), never sent anywhere.

**Gate:** two real matches on an installed 0.6: a click on the timeline matching the post-match numbers, a mark made in
game found on the timeline, the opacity seen over the game, a CSV opened in a spreadsheet, and a note shown on the
lane card.

## 0.7 · Post-match coaching: the game, your lane and your build

Chosen by the owner on Nov 9, 2026, with one rule in their own words: "dont want to give more information overload in
game, but more post match coaching/analysis". So nothing here adds to the overlay; it is all in the match history.
Same data rules as before: public match records, the analytics and assets endpoints, local app data. In order:

- [x] Team net worth graph: on an opened game, both teams' total souls through the match, with the gap between them
  shaded in the leading team's colour and the biggest swing named ("the game turned at 24:10: −6.2k in 3 minutes"),
  from the per-player series the history already fetches. Clicking it opens the same moment bubble as the soul
  timeline. *Nov 9: `HistoryMath.TeamWorth` (every 30 s, empty when a player's series is missing) and `BiggestSwing`
  (the steepest 3 minutes, from 1k), `Controls/TeamWorthChart`; the line under its caption says how much of the game
  your team led.*
- [x] Lane graph: on an opened game, your souls against your lane opponents' for the first 10 minutes, with the
  difference at 5:00 and 10:00; over the page, a lane won/lost record per hero ("Lane on Haze: won 6 of 9"). From the
  match records' lane assignments and series; nothing extra is fetched. *Nov 9: `HistoryPlayer.Lane` from the bulk
  call's `assigned_lane` (the detail cache key moved to `md6:`, so every cached game is fetched once more),
  `HistoryMath.Lane` (you against the average of the enemies in your lane, every 30 s to 10:00) and `LaneRecords`;
  the chart is a second `SoulTimeline` with the opponents as its dashed line.*
- [x] Add a match by id: the match history takes a pasted match id (from the in-game match details) and asks
  deadlock-api to fetch it from Valve, once now and once an hour later, for a match the start-up catch-up cannot see
  any more; the game shows as a processing card until it arrives. Through the single-match endpoint's Steam fallback
  (3 an hour), so one id at a time. *Nov 9: `Core/History/PastedMatchId` (a bare number or a link; 7 to 11 digits, not
  a SteamID64), kept as a `PlayedMatch` with `Added`, asked for by `PostMatchCoordinator.Request` quietly and never
  during a match; the history's existing bulk call builds its card once the API has it.*
- [x] Build suggestions: an opened game lists what to change in its build: the items the rank gate's players buy on
  that hero that you skipped or bought late, each with how much it lifts their win rate and when they buy it, and the
  items you bought that they rarely do. Over the page, the change that recurs most ("Buy Spirit Shielding by 15:00:
  skipped in 6 of 8 Haze games"). From the item timings and item stats the history already caches. *Nov 9:
  `Core/Builds/BuildReview` (core items: bought in 40% of the rank's games next to its most bought item, 1,250 souls and
  up; late from 2 minutes; rare under 10%; win rates from 100 games), a BUILD section on each opened game and a "Build
  changes" card for the page; a skipped item that loses more than usual is never suggested.*
- [x] Build plan: your own item order per hero, written in the match history (from the suggestions or by hand), kept
  in local app data; every game on that hero is marked with how closely you followed it and when you fell behind it,
  and the page shows the record with and without it. *Nov 9: `Core/Builds/BuildPlans` (12 items at most; a game is
  checked against as many of the plan's items as it bought big items, and kept to it at three in four; off plan where
  its buys first stop matching), `settings.buildPlans` (in settings backups), "Use this build as my plan" on each
  opened game and a **Build plans** card to type one, clear one and read each one's record.*

**Gate:** two real matches on an installed 0.7: the team graph's swing matching what happened, the lane graph against
the in-game scoreboard at 10:00, a match added by id showing up, and the build suggestions read back against the
game's purchases.

## 0.8 · Your games by hero and side by side, a quicker history

Chosen by the owner on Nov 18, 2026, with two of their own: matches still processing become one reminder instead of
cards ("instead of showing a seperate "processing" match in the history lets just put a reminder that floats on the
bottom of the screen that says something along the lines of "x matches processing""), and they are dropped 48 hours
after the match with one last ask ("those matches are likely ever to be discovered and just nag the user"). In order:

- [x] Processing reminder: the match history shows no processing cards; a reminder floats at the bottom of the window,
  "2 matches processing · deadlock-api has not stored them yet", with what helps (open them in Deadlock's match
  history, then Send my matches, or Add by id). A match the API has not stored 48 hours after it ended is asked for
  one last time and then dropped from the reminder. *Nov 18: `PlayedMatches.Processing` (48 h; kept 3 days so the
  last ask can come), `TakeExpiredAsync`, asked for by `PostMatchCoordinator` at start-up and on its hourly pass, quietly
  and never during a match.*
- [x] Faster history: the match history opens on the games already cached at once, and fetches what is new behind
  them; a line says what is still loading. *Nov 18: `MatchHistoryService.GetCachedAsync` (the history list as last
  fetched, even expired, and only cached details; no call) shown first, then `GetAsync`; `ICache.GetAnyAsync`.*
- [x] Hero page: one page per hero you play, from the history already cached: record and souls a minute, pace against
  the rank gate by phase, item timings, lane record, the heroes that beat you on it and your build plan for it. From a
  hero's name on the summary or the trends. *Nov 18: the hero filter is the page: `Core/History/HeroOverview` (record,
  souls a minute, KDA and the newest five games against the rest, over the up to 100 history rows) heads it in a card
  with the lane and plan records and a way back; a hero in Main heroes opens it.*
- [x] Compare two games: two soul timelines on one chart (your best game on the hero against the one opened, or any
  two picked), with the gap between them and where it opened. *Nov 18: a COMPARE section on each opened game card, its
  picker on your best game on the hero (by souls a minute, among the page's games with a soul timeline) or any other;
  `Core/History/GameComparison` reads the gap at the shorter game's end, the widest gap, and the three minutes it moved
  most toward its final side.*

**Gate:** two real matches on an installed 0.8: a match still processing shown only in the reminder and gone after 48
hours, the history opening on cached games at once, a hero page matching the cards it sums up, and a comparison of two
games read back against both.

## 0.9 · Release candidate: easier setup, a calmer overlay, ready for 1.0

The owner's other picks for Nov 18, 2026. The build to take through M11's gate. In order:

- [x] Easier OCR setup: the calibration tool finds the clock and souls boxes on its own on the common resolutions
  (16:9, 16:10 and 21:9, from 1080p up), checks them against a live reading, and keeps the manual boxes for the rest.
  *Nov 18: **Find the boxes for me** in the calibration tool. `Ocr/HudAutoFind` tries boxes around the preset for the
  window's shape, nearest first (shifted by up to half a box, 15% smaller to 25% larger), reads each as the OCR source
  does, and keeps the first that reads clean and steady over two more readings a second apart (`CalibrationCheck`).
  A box it cannot find stays as it was. The wizard's OCR step says to use it. To check on the owner's PC: 16:10 and 21:9.*
- [x] Overlay declutter: fewer panels on by default, and a **Minimal** layout preset with only the pace strip and the
  timers; the first-run wizard offers Minimal or Full. *Nov 18: new installs start on a **Standard** built-in (the
  sparkline, personal line, session card, next item and enemy tendencies off; `PanelSettings.All` is Full); Minimal
  drops objectives too; the wizard's last page offers Minimal, Standard or Full and keeps moved panels. The screenshots
  run on settings of their own (a scratch file) with every panel on, so a run on a player's PC never touches theirs.*
- [x] 1.0 readiness pass: the first-run wizard's rough edges from the owner's checks, unhandled errors written to the
  local log with a "the app hit an error" line in the tray, settings nobody changes folded under Advanced, and a
  fresh-PC dry-run checklist in `docs/release.md`. *Nov 18: errors nothing caught go to the log (UI thread: handled and
  the app keeps running; background tasks: observed; a fatal one is written before the process ends), and the tray
  says so at most every ten minutes (`Core/Diagnostics/ErrorNotice`), a click opening the logs folder. Settings folds
  the rows almost nobody changes behind **Show advanced settings**. `docs/release.md` has the ten-step fresh-PC dry
  run. The wizard's own rough edges wait on the owner's checks.*

**Gate:** M11's: a fresh Windows PC installs 0.9, sets up OCR without drawing a box, plays three matches with every
panel working, and updates to the next build.

## M11 · Release 1.0

*Nov 18, 2026: the owner called 1.0 on 0.9's code, ahead of its gate. 1.0.0 is 0.9.0 (merged, never published) with
the version number. The gate below and the three open player checks are not done; they carry into 1.0.x, and a fix
any of them calls for ships as 1.0.1 or later.*

- [x] Close every "Still open" item in `docs/verification/api.md`, or drop the feature that depends on it. *Nov 18:
  shipped with three left open, each one already said so in the app: the Steam content log patterns only back up
  the console log; the camp and crate respawn times are labelled "not yet checked" in Settings and the log records
  every respawn seen; the self-hosted live-events latency only matters to someone who runs that container.* *Oct 30:
  closed the Direct feed end to end (note 23), the stats cadence and the WebSocket idea (superseded). Oct 31: the
  hosted live query works again with bare table names (note 34), so the Direct feed's fallback is back. What is left needs a player's PC: the list is in "Player checks"
  in that file.*
- [x] Patch-day checklist: `tools/DeadlockScout.PatchCheck` prints what changed since its last run (game build, heroes
  and items, from the assets endpoints), the benchmarks' patch key and how to roll it, and the timers' spawn
  defaults, and with `--replay` runs a replay or live broadcast through ReplayCheck; exits 1 when something changed.
- [x] Performance budget: under 2% CPU and 400 MB (OCR on) during a match on a mid-range PC, measured and logged.
  `PerformanceMeter` reads our process's CPU time, working set and .NET heap every 5 s while a match is live and sums
  them up against the budget in Diagnostics and the log at each match's end; "Memory now" in Diagnostics shows it
  live. Two real 42–43 minute matches with OCR on (notes 36, 37): CPU 0.3–0.4% average, memory 337–363 MB peak.
  The budget was 200 MB before anything was measured; the floor is WPF, the .NET runtime and Windows OCR (about
  275 MB at rest, a .NET heap of only 41–95 MB), so it moved to 400 MB rather than 200 MB being chased by trimming.
  Windows OCR now loads on first use, so with OCR off it costs nothing.
- [x] README and troubleshooting rewritten for players, not developers: the README covers what it does, whether it
  is safe, what you need, install, first start, hotkeys and privacy; `docs/features.md` has every feature and
  screenshot, `docs/troubleshooting.md` goes symptom by symptom, `docs/development.md` has building and the tools.
- [x] Installer and updates: a signed installer with auto-update from GitHub releases; the tray offers the update
  between matches only. *Oct 31: the installer (`installer/`, Inno Setup, per user, no administrator rights, .NET 10
  runtime check, keeps settings on uninstall unless asked) and the in-app updater are in; releases carry a manifest
  signed with the owner's offline key (`docs/release.md`, fingerprints pinned), and installed copies refuse anything
  else. v0.1.1 was the first release: an installed 0.1.0 offered it, installed it and restarted as 0.1.1 (note 39).
  Build hardening (lock files, pinned Actions, minimal workflow permissions) is the next line.*
- [x] Build hardening: NuGet lock files with locked restore, GitHub Actions pinned to commit SHAs, and each workflow
  with the least permissions it needs, so a compromised dependency or Action cannot slip into a signed release.
  *Oct 31: every project, the vendored DemoFile included, has a `packages.lock.json` and CI restores locked;
  `nuget.config` maps every package to nuget.org only; checkout, setup-dotnet and upload-artifact are pinned to the
  commits of their current v4 tags; CI's token is read-only, the release job may only create its draft, the
  screenshots job only push its images (`docs/release.md`, "What protects players"). Later the same day: the release
  workflow attests the installer's provenance and the owner verifies it before signing; NuGet's audit fails the
  build on a moderate or worse advisory; Dependabot proposes weekly bumps a week after release; the API key goes only
  to deadlock-api.com's hosts and never follows a redirect elsewhere.*

- [ ] Process hardening: moved to 0.3 ("Ready for 1.0").

**Gate:** a fresh Windows PC installs 1.0, plays three matches with every panel working, and updates to 1.0.1.
*Not yet run (see the note at the top): the fresh-PC dry run in `docs/release.md` is how.*

## 1.1 · Coaching on fights and farm, and fixes from real use

*Dec 10, 2026: the owner picked fixes from real use and new coaching for 1.1 (not Street Brawl pace). Standard games
only, like the rest of the coaching. Each line is one PR; fixes found in play ship as 1.0.x/1.1.x patches between
them and do not need a line.*

Fixes from real use:

- [x] Copy check results gains the live feed's last match (live/url tokens spent and waited for, roster retries, how
  long the roster took, which stream it ended on) and OCR's read rate per box, so a report from a bad night needs no
  log upload.

New coaching:

- [x] **Fight stats against your rank**: on an opened game, your player damage, objective damage, damage taken and
  accuracy per minute against your hero's average at the rank gate, each a chip with its gap; a card over the page
  pools them, so the hero page shows the same over that hero's games. *Dec 11: the rank's rates come from the soul
  sources' 40-match sample (one cached call for both), not `analytics/hero-stats`, which has no minutes played (api
  note 45). Damage taken is shown but never judged: a frontliner is meant to take it.*
- [x] **Last hits and denies at 10:00**: the laning card adds your trooper kills and denies by 10:00 against the rank
  gate, and the goals gain "at least N trooper kills by 10:00". *Dec 11: named trooper kills, since the match record's
  per-sample `creep_kills` (the only count with a value at 10:00) is not its end-of-match `last_hits` (74 against 177
  in the checked match); the rank's average comes from the soul sources' sample like the fight stats, read between the
  samples either side of 10:00 (api note 45).*
- [x] **Ability order check**: on an opened game, the order you took your ability points against the best-winning
  complete order at your rank (`ability-order-stats`, already fetched for the build hint): "You maxed 2 first; at
  Oracle, maxing 1 first wins 54% over 1,820 games". Shown only when the gap is 3 points or more. *Dec 11: compared by
  the ability maxed first, pooling every complete order that maxes it first (a whole order rarely repeats), each choice
  with at least 100 games; your points come from the match record's item list, where each ability point is its own
  entry (checked on a real match).*
- [x] **Focus for the next game**: one card in Overview and over the match history that picks your weakest area over
  your last 20 standard games against the rank gate (laning pace, laning deaths, unspent souls at deaths, fight
  stats, last hits) and gives one target for the next game; at match start the overlay shows it for 60 s under the
  pace strip ("Focus: one laning death at most"), and the post-match report says whether you hit it. *Dec 11: each
  area is weighed by how far it is past its own line (laning pace and damage 5% and 10% behind the gate, trooper kills
  10%, a laning death a game, a quarter of deaths with 3k+ unspent), with 6 games that can say; worked out between
  matches by the session refresh; a Street Brawl match drops the line and is not judged.*

**Gate:** three real matches on 1.1: the fight stats, last hits and ability order cards fill in for each, and the
focus line shows at the start and is judged at the end.

## 2.0 · One app: a streamlined, cohesive window, a score for every game

*Dec 12, 2026: planned with the owner from the 2.0 mockups (canvas "DeadlockScout 2.0 UI directions": A's Home with B's
Games, picked Dec 11) and a look at what players value in other improvement tools (lobby scouting, benchmarks at
your rank, a grade per game, builds that fit the game; and what they dislike: ads, frame drops, clutter). The overlay
keeps its layout. Each line is one PR; fixes from real use ship as 1.1.x between them.*

Foundation:

- [x] **One set of parts**: tile, chip, card, section header, game row, tab strip and empty state as shared styles and
  templates in `Themes/`, with one type scale and one spacing scale; today's windows switch to them with no change in
  what they show, so every later line only arranges parts. *Dec 12: `Themes/Parts.xaml`, merged after `Theme.xaml`; the
  match history's shared templates (deltas, item and hero squares, pills) moved there unchanged, the Overview's card
  titles use `CardTitle`.*
- [x] **The new shell**: one main window with Home, Games, Heroes and Settings in the sidebar (Diagnostics moves under
  Settings), the status pill in its header, and the overlay switches at the sidebar's foot; the match history stops
  being a window of its own (its hotkey and tray item open the Games page). *Dec 12: the history, settings and
  diagnostics windows became pages (`History/GamesPage`, `Settings/SettingsPage`, `Diagnostics/DiagnosticsPage`) as they
  were, so the later lines rebuild them in place; Heroes says where to look until its page lands.*

Pages:

- [x] **Home**: four tiles (today, rank with its forecast, pace against the gate over 20 games, last week), the next
  game focus with its progress since it was set, the last match with its chips and the focus result, and the four
  newest games, each a link into Games.
- [x] **Games, list and header**: your games on the left (mode, hero, ranked and friend filters, one line for the
  page's record against the gate), the picked game's header on the right (result, line, focus pill, Copy as image).
- [x] **Games, Summary and Laning tabs**: phases, team souls, the soul timeline with deaths and marks, the top three
  things to change (one each from build, fights and spending); the lane at 10:00, trooper kills and denies, the lane
  graph and the matchup note. *Dec 12: the rest of the game waits on a "More" tab until the next line splits it into
  Fights and Build.*
- [x] **Games, Fights and Build tabs**: the four fight tiles and the deaths with souls unspent; the purchases against
  the gate, the plan check, the ability order and counter items; then the old history window's code is removed.
  *Dec 12: souls by source moved to Summary; the tile template moved to `Parts.xaml` for Home and Fights alike.*
- [x] **Heroes**: one page per hero (pool against the meta, record, pace, lane record, plan, matchup notes) and the
  summaries that pooled the history page (phases, soul sources, fights, item timings, goals, heroes that beat you),
  now over that hero's games or all of them. *Dec 12: the same history control in a heroes mode (your heroes on the
  left in place of your games); Games now opens on its newest game and no longer carries the page-wide sections.*
- [x] **Settings and Diagnostics** in the shell's style: the same sections, the section list on the left, and
  Diagnostics with Copy check results as its last section.

New in 2.0:

- [x] **A score for every game**: 0–100 against your rank gate on that hero, from what the app already measures
  (laning, mid and late pace, the lane at 10:00, fights, deaths and souls unspent at them, build timing), each part's
  weight shown; in the game's header, as a colour in the games list, broken down on Summary, and its 20-game trend on
  Home. Derived when shown, never stored; a game without a gate gets no score rather than a guess. *Dec 12:
  `Core/History/GameScore`: each part is 50 level with the gate and moves 2.5 points per 1% (100 at 20% ahead); weights
  laning 20%, mid 15%, late 10%, trooper kills 10%, damage 15%, objective damage 10%, spending 10%, item timing 10%,
  scaled over the parts a game can say. Home's tile takes the pace tile's place once there are scores.*
- [x] **Focus progress**: the focus's measure before it was set and since ("laning deaths: 1.8 → 1.1 a game over 6
  games"), on Home and the focus card; a focus hit four games in five is marked done and the next one offered.
  *Dec 12: the focus as picked (area, target and its words, when, its measure then) is kept in settings.json's
  `focus` (local only) so its target does not move as you improve; a done area is skipped for 14 days
  (`Core/History/FocusKeeper`).*
- [x] **Monthly recap**: your month on one card (games, record, rank change, score trend, most improved area, best
  game) on Home on the first days of a month, with Copy as image like the share card.
  *Dec 12: shown in a month's first 7 days, local time; each game scored against the gate on its hero at your
  current rank goal; the area is the score part that rose most (3+ points) from the month's first half to its second
  (`Core/History/MonthlyRecaps`).*
- [x] **Discord status** (optional, off by default): "In a match · Haze · 14:00" through the Discord app on this PC
  (its local connection, nothing sent anywhere else); Settings switch.
  *Dec 12: `Core/Social/DiscordPresence` (the pipe's frames and the status payload) and `Services/DiscordStatusService`;
  your own matches only, the time from the match clock's start, cleared at the end. Discord shows the status under an
  application's name, so it needs DeadlockScout's application id (`discord.applicationId`), registered once by the
  owner on Discord's developer portal; until then the switch says so.*

Release:

- [x] **2.0 screenshots and docs**: every page's shot from the demo data, `docs/features.md` rewritten by page, and the
  README's first lines saying what sets it apart: standalone, no ads, no Overwolf, nothing injected, a calm overlay.
  *Dec 12: features.md opens with Home, Games (a shot per tab), Heroes, Settings and Diagnostics, first run and the
  overlay, then every feature in detail; the README says what the app is not.*

**Gate:** a 1.1 install updates to 2.0 with its settings and history kept; three real matches fill Home, Games (all
four tabs and the score) and Heroes; the focus progress and the score trend move after them. Checked on the owner's PC
as check 28 of `docs/verification/checks-0.2.md`.

Fixes from real use (2.0.x):

- [x] **A frame the glyph reader could not take ended OCR for the match** (Dec 13 log, 18 matches on 2.0.0, 16 of
  them Street Brawl, where OCR read nothing at all; the 2 standard matches read normally): a wide, faint shape cut into
  pieces too small to keep left the glyph segmenter with nothing, it threw ("Sequence contains no elements" from
  `GlyphSet.IconSpan`, five times, all in Street Brawl), and the exception ended the OCR source for the rest of the
  match, logged only later by the finalizer. The segmenter now returns no glyphs, and a pass that throws is a failed
  reading, logged once a match, while OCR keeps reading. Why Street Brawl's HUD reads nothing is its own question.
- [x] **One match's metadata over its quota** (same log: nine 429s, "limit 3, period 3600"): the single-match call
  shared the bulk call's 10 a minute. It has its own limit now, 2 in any hour (`api.limits.matchFetchPerHour`), refused
  at once when spent; and it is kept for asking Steam: a processed match's report and the personal benchmark go
  through the bulk call.
- [x] **Street Brawl a standard game** (Dec 14: a 4v4 game of 15:32 at 2,189 souls a minute was scored 80 against the
  Acolyte gate, "+211%" in mid game, and judged against the focus): the bulk metadata call now writes `game_mode` as a
  name ("StreetBrawl"), the parser read only numbers, and a game with no mode counts as standard. It reaches the app
  through metadata whenever the match history has not listed a game yet. The mode is read as a number or a name, the
  player count settles it (8 is Street Brawl, 10 or more standard; the log says when the API disagrees), and history
  rows are put right from their match's players.
- [x] **Sanity checks before any comparison** (`Core/History/GameSanity`): a game is measured against a standard gate
  only when it can be one: not Street Brawl, under 1,700 souls a minute over the match, and no phase more than 150%
  ahead of the gate. Otherwise no score, no focus verdict, no gate line, fight, 10:00, soul source, item timing or build
  comparison; the card says why ("Not measured against the Acolyte gate: Street Brawl").
- [x] **OCR off in Street Brawl**: its HUD is not where the boxes are, so OCR stands down once the roster says the
  match is a brawl (logged once), and the "box not read" warning waits until the mode is known instead of coming 45 s
  into every brawl.

## After 1.0

Not part of the release; picked up only once 1.0 has shipped. First come 1.0's own gate and the open checks
(`docs/verification/checks-0.2.md`), and any fix they call for as 1.0.x.

- [ ] Code-signing the installer and the app (Authenticode, e.g. Azure Trusted Signing), so Windows names the publisher
  and Smart App Control lets a downloaded installer run. Not planned while DeadlockScout is a personal project
  (decided Nov 2, 2026); `docs/troubleshooting.md` covers installing without it.

- [ ] Statlocker data (statlocker.gg/api), only if a key is ever on hand: the API needs one, and keys are given out by
  hand on application, which the owner chose not to make for 1.0. What it would add on top of deadlock-api:
  - Lobby scouting: one batch profile call (up to 100 accounts) for each player's performance-based estimated rank,
    Season 1 ranked/casual ranks and Valve rank with their calibration games, to flag a player whose estimate sits
    well above or below their badge.
  - Post-match: MVP score and team placement, damage per minute, kill participation, accuracy, lane stats and the
    damage matrix, none of which deadlock-api's match data has.
  - Constraints: a user-supplied key in the settings (never shipped in the app); limits per key of 1,000 match and
    10,000 account requests an hour on a sliding window; a "Powered by Statlocker" credit wherever its data shows;
    an early-access API whose field names will change in v2, so tolerant DTOs. A second HTTP client means the seam
    rule in `CLAUDE.md` names it alongside `DeadlockApiClient`, behind the same rate limiter, cache and match gate.
