using System.Globalization;
using Avalonia.Media;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// What a game's timeline adds to its scoreboard: your lane against your opponent at
/// 10 and 15 minutes (CS, gold, XP) and the race to level 6, your gold and CS leads minute by minute (your team's gold
/// in ARAM), on Summoner's Rift your deaths before 14 minutes and who was in on them, your early kills and the game's
/// firsts, your skill order and what you bought when. As a support, the CS figures give way to the support quest race,
/// the bottom lane pair's gold against theirs, vision, roams, deaths caught out and the wards placed before objectives.
/// In ARAM: your share of your team's damage, damage taken, healing and shielding and crowd control (ranked among the
/// ten) and the job that makes, both teams' comps, the teamfights, towers on the gold chart, when your first two
/// legendary items were done against everyone else, time dead, snowball hits and poro explosions. Top and mid add the
/// lane duel (kills on your opponent and theirs on you before 14:00, solo kills) and the turret plates in your lane; mid
/// its roams and your part in your jungler's fights and epic monsters; both mid and the ADC your share of the team's
/// damage; the ADC the bottom lane pair, the first two items against the enemy ADC's, the gold on hand at each trip to the
/// shop and how each death after 14:00 came about.
/// </summary>
public sealed class GameTimelineViewModel
{
    private static readonly string[] SkillLetters = ["", "Q", "W", "E", "R"];

    public GameTimelineViewModel(GameDataSnapshot game, RiotMatch match, RiotTimeline timeline, int me, int opponent, string? opponentName)
    {
        var meTeam = me >= 0 && me < match.Players.Count ? match.Players[me].Team : 100;
        var lane = opponent >= 0;
        int Gold(RiotTimelineFrame f) => lane
            ? f.Gold(me) - f.Gold(opponent)
            : Enumerable.Range(0, match.Players.Count).Sum(i => match.Players[i].Team == meTeam ? f.Gold(i) : -f.Gold(i));

        // Lane at 10 and 15 minutes (only if the game got there), and the race to 6.
        var report = new LaneReport(match, timeline, me, opponent, MainWindowViewModel.IsLegendary(game));
        Report = report;
        var support = me >= 0 && match.Players[me].Role == Position.Support ? report.Support : null;
        IsSupport = support is not null;
        var jungle = me >= 0 && match.Players[me].Role == Position.Jungle ? report.Jungle : null;
        IsJungle = jungle is not null;
        var duel = report.Duel;
        var mid = report.Mid;
        var adc = report.Adc;
        var adcPair = adc is not null ? report.Support : null;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        string? NameOf(int player) => player >= 0 && player < match.Players.Count ? byKey.GetValueOrDefault(match.Players[player].Champion)?.Name : null;
        var stats = new List<TimelineStatViewModel>();
        // ARAM has no lanes: its own figures instead (below).
        var isAram = match.Map == 12 && me >= 0;
        foreach (var at in isAram ? [] : report.Snapshots)
        {
            if (support?.PairAt(at.Minute) is { } pair)
                stats.Add(Stat(L.F("Bottom lane gold at {0}", at.Minute), pair.Gold, pair.TheirGold, gold: true));
            else if (jungle?.At(at.Minute) is { } camps)
            {
                stats.Add(Stat(L.F("Jungle CS at {0}", at.Minute), camps.Cs, camps.OpponentCs, gold: false));
                stats.Add(Stat(L.F("Gold at {0}", at.Minute), at.Gold, at.OpponentGold, gold: true));
            }
            else if (support is null)
            {
                stats.Add(Stat(L.F("CS at {0}", at.Minute), at.Cs, at.OpponentCs, gold: false));
                stats.Add(Stat(L.F("Gold at {0}", at.Minute), at.Gold, at.OpponentGold, gold: true));
                if (adcPair?.PairAt(at.Minute) is { } bot)
                    stats.Add(Stat(L.F("Bottom lane gold at {0}", at.Minute), bot.Gold, bot.TheirGold, gold: true));
            }
            stats.Add(Stat(L.F("XP at {0}", at.Minute), at.Xp, at.OpponentXp, gold: true));
        }
        if (!isAram && report.MyLevel6 is { } six)
        {
            if (report.Level6Lead is { } lead)
                stats.Add(new TimelineStatViewModel(L.T("Level 6"), L.F("{0} vs {1}", Clock(six), Clock(report.OpponentLevel6!.Value)),
                    lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
                    Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted), six, report.OpponentLevel6!.Value, LowerIsBetter: true));
            else stats.Add(new TimelineStatViewModel(L.T("Level 6"), Clock(six), "", Palette.Hex(Palette.Muted)));
        }
        if (support is not null)
        {
            if (support.MyQuest.Done is { } done)
            {
                if (support.QuestLead is { } lead)
                    stats.Add(new TimelineStatViewModel(L.T("Support quest"), L.F("{0} vs {1}", Clock(done), Clock(support.OpponentQuest!.Done!.Value)),
                        lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
                        Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted), done, support.OpponentQuest!.Done!.Value, LowerIsBetter: true));
                else stats.Add(new TimelineStatViewModel(L.T("Support quest"), Clock(done), "", Palette.Hex(Palette.Muted)));
            }
            stats.Add(Stat(L.T("Vision score"), support.Vision, support.OpponentVision, gold: false));
            if (support.HasWards) stats.Add(Stat(L.T("Wards placed"), support.WardsPlaced, support.Opponent >= 0 ? support.OpponentWardsPlaced : null, gold: false));
            stats.Add(new TimelineStatViewModel(L.T("Control wards"), support.ControlWards.ToString(L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.HasWards) stats.Add(new TimelineStatViewModel(L.T("Wards destroyed"), support.WardsCleared.ToString(L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.HealShield > 0)
                stats.Add(new TimelineStatViewModel(L.T("Healing and shielding on allies"), support.HealShield.ToString("N0", L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.Saves > 0)
                stats.Add(new TimelineStatViewModel(L.T("Allies saved"), support.Saves.ToString(L.Culture), "", Palette.Hex(Palette.Good)));
        }
        if (jungle is not null)
        {
            // The first clear, ahead of the 10 and 15 minute figures.
            if (jungle.At(JungleReport.FirstClearMinute) is { } clear)
                stats.Insert(0, Stat(L.F("Jungle CS at {0}", JungleReport.FirstClearMinute), clear.Cs, clear.OpponentCs, gold: false));
            stats.Add(Stat(L.T("Ganks before 14:00"), jungle.MyGanks.Count, jungle.HasOpponent ? jungle.TheirGanks.Count : null, gold: false));
            if (jungle.HasStats)
            {
                stats.Add(Stat(L.T("Camps on their side"), jungle.EnemyCamps, jungle.OpponentEnemyCamps, gold: false));
                stats.Add(Stat(L.T("Scuttle crabs"), jungle.Scuttles, jungle.OpponentScuttles, gold: false));
                if (jungle.BuffsStolen > 0) stats.Add(new TimelineStatViewModel(L.T("Buffs stolen"), jungle.BuffsStolen.ToString(L.Culture), "", Palette.Hex(Palette.Good)));
                if (jungle.EpicSteals > 0) stats.Add(new TimelineStatViewModel(L.T("Epic monsters stolen"), jungle.EpicSteals.ToString(L.Culture), "", Palette.Hex(Palette.Good)));
            }
        }
        if (duel is not null)
        {
            if (duel.HasStats) stats.Add(Stat(L.T("Solo kills"), duel.SoloKills, duel.OpponentSoloKills, gold: false));
            if (duel.HasPlates) stats.Add(new TimelineStatViewModel(L.T("Turret plates"), L.F("{0} taken · {1} lost", duel.PlatesTaken, duel.PlatesLost),
                Signed(duel.PlatesTaken - duel.PlatesLost), Palette.Hex(duel.PlatesTaken > duel.PlatesLost ? Palette.Good : duel.PlatesTaken < duel.PlatesLost ? Palette.Bad : Palette.Muted),
                duel.PlatesTaken, duel.PlatesLost));
        }
        if (adc is { HasItems: true })
        {
            if (ItemStat(L.T("First legendary item"), adc.MyItems.First, adc.OpponentItems.First) is { } first) stats.Add(first);
            if (ItemStat(L.T("Second legendary item"), adc.MyItems.Second, adc.OpponentItems.Second) is { } second) stats.Add(second);
        }
        if ((mid is not null || adc is not null) && DamageLine.Of(match, me) is { } damage)
        {
            var theirs = DamageLine.Of(match, opponent);
            var points = theirs is null ? 0 : (int)Math.Round((damage.Share - theirs.Share) * 100);
            stats.Add(new TimelineStatViewModel(L.T("Share of team damage"),
                theirs is null ? damage.Share.ToString("P0", L.Culture) : L.F("{0} vs {1}", damage.Share.ToString("P0", L.Culture), theirs.Share.ToString("P0", L.Culture)),
                theirs is null ? "" : L.F("{0} pts", Signed(points)), Palette.Hex(points > 0 ? Palette.Good : points < 0 ? Palette.Bad : Palette.Muted),
                damage.Share, theirs?.Share ?? double.NaN));
            if (!double.IsNaN(damage.PerThousandGold))
                stats.Add(Stat(L.T("Damage per 1,000 gold"), (int)Math.Round(damage.PerThousandGold),
                    theirs is null || double.IsNaN(theirs.PerThousandGold) ? null : (int)Math.Round(theirs.PerThousandGold), gold: true));
            if (adc is not null && match.Players[me].Stats is not null)
            {
                var dead = damage.TimeDead;
                var theirDead = theirs?.TimeDead;
                var lead = theirDead is { } t ? t - dead : 0;
                stats.Add(new TimelineStatViewModel(L.T("Time dead"), theirDead is { } td ? L.F("{0} vs {1}", Clock(dead), Clock(td)) : Clock(dead),
                    theirDead is null || lead == 0 ? "" : lead > 0 ? L.F("{0} less", Clock(lead)) : L.F("{0} more", Clock(-lead)),
                    Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted), dead, theirDead ?? double.NaN, LowerIsBetter: true));
            }
        }
        // ARAM: your part, the comps, the fights, the towers.
        var aram = isAram
            ? AramReport.For(game, match, me, timeline)
            : null;
        Aram = aram;
        if (aram is not null) stats.InsertRange(0, AramStats(aram, match.Players.Count));
        Stats = stats;

        // CS lead minute by minute, beside the gold lead (a support's: wards placed against the enemy support).
        CsMinSpan = 20;
        if (support is { WardLead.Count: > 1 } && opponentName is not null)
        {
            CsChartTitle = L.F("Wards placed: lead over {0}", opponentName);
            CsMinSpan = 6;
            CsPoints = support.WardLead.Select(p =>
            {
                var minute = p.T / 60.0;
                return new TrendPoint(minute, p.Lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(p.Lead)));
            }).ToList();
        }
        else if (jungle is { JungleCsLead.Count: > 1 } && opponentName is not null)
        {
            CsChartTitle = L.F("Jungle CS lead over {0}", opponentName);
            CsPoints = jungle.JungleCsLead.Select(p =>
            {
                var minute = p.T / 60.0;
                return new TrendPoint(minute, p.Lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(p.Lead)));
            }).ToList();
        }
        else if (support is null && lane && opponentName is not null)
        {
            CsChartTitle = L.F("CS lead over {0}", opponentName);
            CsPoints = report.CsLead.Select(p =>
            {
                var minute = p.T / 60.0;
                return new TrendPoint(minute, p.Lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(p.Lead)));
            }).ToList();
        }
        else
        {
            CsChartTitle = "";
            CsPoints = [];
        }
        CsFormat = Signed;

        // Summoner's Rift: the early game (before 14 minutes).
        ShowEarly = match.Map == 11 && me >= 0;
        GameIconViewModel Icon(int player) =>
            byKey.GetValueOrDefault(match.Players[player].Champion) is { } c
                ? new GameIconViewModel(AssetUrls.ChampionSquare(game.Version, c.ImageFile), c.Name)
                : new GameIconViewModel(null, "");
        EarlyDeaths = report.EarlyDeaths.Select(d => new TimelineDeathViewModel(Clock(d.T), CauseText(d.Cause), d.By.Select(Icon).ToList())).ToList();
        var deaths = report.EarlyDeaths.Count;
        EarlySummary = L.F("Before 14:00: {0} · {1} · {2}",
            L.P("{0} kill", "{0} kills", report.EarlyKills), L.P("{0} assist", "{0} assists", report.EarlyAssists), L.P("{0} death", "{0} deaths", deaths));
        Firsts = report.Firsts.Select(f => new TimelineFirstViewModel(FirstText(f.Kind), Clock(f.T),
            f.Ours ? L.T("Your team") : L.T("Their team"), f.Involved, Palette.Hex(f.Ours ? Palette.Good : Palette.Bad))).ToList();

        // A support's roams, deaths caught out, and wards before objectives (timeline version 3).
        HasSupportPlaces = support is { HasWards: true };
        Roams = support?.Roams.Select(r =>
        {
            var parts = new List<string>();
            if (r.Takedowns > 0) parts.Add(L.P("{0} takedown", "{0} takedowns", r.Takedowns));
            if (r.Objectives > 0) parts.Add(L.P("{0} objective", "{0} objectives", r.Objectives));
            if (r.Deaths > 0) parts.Add(L.T("you died"));
            if (r.PartnerDeaths > 0) parts.Add(L.P("your ADC died", "your ADC died {0} times", r.PartnerDeaths));
            if (r.PartnerCsSwing is { } swing && swing != 0) parts.Add(L.F("ADC CS {0}", Signed(swing)));
            if (parts.Count == 0) parts.Add(L.T("nothing came of it"));
            var bad = !r.Paid && (r.Deaths > 0 || r.PartnerDeaths > 0);
            return new TimelineRoamViewModel(L.F("{0}–{1}", Clock(r.From), Clock(r.To)), string.Join(" · ", parts),
                Palette.Hex(r.Paid ? Palette.Good : bad ? Palette.Bad : Palette.Muted));
        }).ToList() ?? [];
        RoamSummary = support is null ? ""
            : Roams.Count == 0 ? L.T("No roams before 14:00: you stayed on the bottom side.")
            : L.F("{0} before 14:00, {1} with a takedown or an objective.", L.P("{0} roam", "{0} roams", Roams.Count), support.Roams.Count(r => r.Paid));
        CaughtOut = support?.CaughtOut.Select(c => new TimelineDeathViewModel(Clock(c.T),
            c.River ? L.T("Caught out in the river") : L.T("Caught out in their jungle"), c.By.Select(Icon).ToList())).ToList() ?? [];
        Setups = support?.Setups.Select(s => new TimelineSetupViewModel(MonsterText(s.Monster), Clock(s.T), s.Ours ? L.T("Your team") : L.T("Their team"),
            Palette.Hex(s.Ours ? Palette.Good : Palette.Bad), L.F("Your wards: {0} · team {1} · theirs {2}", s.YourWards, s.TeamWards, s.EnemyWards))).ToList() ?? [];

        // A jungler's ganks and epic monsters.
        TimelineRoamViewModel GankRow(Gank g) => new(Clock(g.T), LaneText(g.Lane) + " · " + g.Outcome switch
        {
            GankOutcome.Takedown => L.P("{0} takedown", "{0} takedowns", g.Takedowns),
            GankOutcome.Traded => L.P("{0} takedown", "{0} takedowns", g.Takedowns) + " · " + L.T("you died"),
            GankOutcome.Died => L.T("you died"),
            _ => L.T("nothing came of it"),
        }, Palette.Hex(g.Outcome switch { GankOutcome.Takedown => Palette.Good, GankOutcome.Died => Palette.Bad, GankOutcome.Traded => Palette.Gold, _ => Palette.Muted }));
        Ganks = jungle?.MyGanks.Select(GankRow).ToList() ?? [];
        GankSummary = jungle is null ? ""
            : jungle.MyGanks.Count == 0 ? L.T("No ganks before 14:00.")
            : L.F("{0} before 14:00, {1} with a takedown and no death.", L.P("{0} gank", "{0} ganks", jungle.MyGanks.Count), jungle.MyGanks.Count(g => g.Paid));
        TheirGankSummary = jungle is { HasOpponent: true } && opponentName is not null
            ? L.F("{0}: {1} before 14:00 ({2}).", opponentName, L.P("{0} gank", "{0} ganks", jungle.TheirGanks.Count),
                string.Join(", ", Enum.GetValues<RiftLane>().Where(l => jungle.TheirGanks.Any(g => g.Lane == l))
                    .Select(l => $"{LaneText(l)} {jungle.TheirGanks.Count(g => g.Lane == l)}")) is { Length: > 0 } lanes ? lanes : L.T("none"))
            : "";
        Epics = jungle?.Epics.Select(e => new TimelineSetupViewModel(e.Count > 1 ? L.F("{0} ×{1}", MonsterText(e.Monster), e.Count) : MonsterText(e.Monster),
            Clock(e.T), e.Ours ? L.T("Your team") : L.T("Their team"), Palette.Hex(e.Ours ? Palette.Good : Palette.Bad),
            e.You ? (e.Ours ? L.T("You were in on it") : L.T("You were there")) : e.Near ? L.T("You were near") : L.T("You weren't there"))).ToList() ?? [];

        // Top and mid: the lane duel and the plates.
        IsDuel = duel is { HasOpponent: true } && opponentName is not null;
        if (IsDuel)
        {
            var parts = new List<string> { L.F("won {0}, lost {1}", duel!.Won, duel.Lost) };
            if (duel.HasPlates) parts.Add(L.F("plates {0}–{1}", duel.PlatesTaken, duel.PlatesLost));
            if (duel.Tower is { } tower) parts.Add(tower.Ours ? L.F("their tower fell first ({0})", Clock(tower.T)) : L.F("your tower fell first ({0})", Clock(tower.T)));
            DuelSummary = L.F("Against {0} before 14:00: {1}.", opponentName!, string.Join(" · ", parts));
            string HelpText(DuelHelp help, bool won) => help switch
            {
                DuelHelp.Alone => L.T("alone"),
                DuelHelp.Jungler => won ? L.T("with your jungler") : L.T("with their jungler"),
                _ => won ? L.T("with a teammate's help") : L.T("with help from another lane"),
            };
            DuelKills = duel.Kills.Select(k => new TimelineRoamViewModel(Clock(k.T),
                (k.Won ? L.F("You killed {0}", opponentName!) : L.F("{0} killed you", opponentName!)) + " · " + HelpText(k.Help, k.Won),
                Palette.Hex(k.Won ? Palette.Good : Palette.Bad))).ToList();
            Plates = duel.Plates.Select(p => new TimelineRoamViewModel(Clock(p.T),
                p.Ours ? (p.ByLaner ? L.T("Plate: you") : L.T("Plate: your team")) : (p.ByLaner ? L.F("Plate: {0}", opponentName!) : L.T("Plate lost")),
                Palette.Hex(p.Ours ? Palette.Good : Palette.Bad))).ToList();
            HasPlateTimeline = duel.HasPlates;
        }
        else
        {
            DuelSummary = "";
            DuelKills = [];
            Plates = [];
        }

        // Mid: roams and your part in your jungler's fights and epic monsters.
        IsMid = mid is { HasPlaces: true };
        MidRoams = mid?.Roams.Select(r =>
        {
            var parts = new List<string>();
            if (r.Takedowns > 0) parts.Add(L.P("{0} takedown", "{0} takedowns", r.Takedowns));
            if (r.Objectives > 0) parts.Add(L.P("{0} objective", "{0} objectives", r.Objectives));
            if (r.Deaths > 0) parts.Add(L.T("you died"));
            if (r.CsSwing is { } swing && swing != 0) parts.Add(L.F("CS {0}", Signed(swing)));
            if (r.PlatesLost > 0) parts.Add(L.P("{0} plate lost", "{0} plates lost", r.PlatesLost));
            if (parts.Count == 0) parts.Add(L.T("nothing came of it"));
            return new TimelineRoamViewModel(L.F("{0}–{1}", Clock(r.From), Clock(r.To)), string.Join(" · ", parts),
                Palette.Hex(r.Paid ? Palette.Good : r.Deaths > 0 ? Palette.Bad : Palette.Muted));
        }).ToList() ?? [];
        MidRoamSummary = mid is null ? ""
            : MidRoams.Count == 0 ? L.T("No roams before 14:00: you stayed in mid.")
            : L.F("{0} before 14:00, {1} with a takedown or an objective.", L.P("{0} roam", "{0} roams", MidRoams.Count), mid.Roams.Count(r => r.Paid));
        string PresenceText(Presence p) => p switch
        {
            Presence.In => L.T("You were in on it"),
            Presence.Near => L.T("You were near"),
            _ => L.T("You weren't there"),
        };
        JungleHelp = mid?.Help.Select(h => new TimelineSetupViewModel(
            h.IsFight ? L.P("Fight with your jungler · {0} kill", "Fight with your jungler · {0} kills", h.Count)
                : h.Count > 1 ? L.F("{0} ×{1}", MonsterText(h.Monster!), h.Count) : MonsterText(h.Monster!),
            Clock(h.T), h.IsFight ? (h.Ours ? L.T("Won") : L.T("Lost")) : h.Ours ? L.T("Your team") : L.T("Their team"),
            Palette.Hex(h.Ours ? Palette.Good : Palette.Bad), PresenceText(h.You))).ToList() ?? [];

        // The ADC: deaths after 14:00.
        IsAdc = adc is not null;
        LateDeaths = adc?.LateDeaths.Select(d => new TimelineDeathViewModel(Clock(d.T), d.Kind switch
        {
            LateDeathKind.FirstInFight => L.T("First of your team to die in a fight"),
            LateDeathKind.LaterInFight => L.T("Died in a fight, after a teammate"),
            _ => L.T("Caught alone"),
        }, d.By.Select(Icon).ToList())).ToList() ?? [];
        LateDeathSummary = adc is null ? ""
            : adc.LateDeaths.Count == 0 ? L.T("No deaths after 14:00.")
            : L.F("After 14:00: {0} · {1} first of your team in a fight · {2} caught alone.", L.P("{0} death", "{0} deaths", adc.LateDeaths.Count),
                adc.LateDeaths.Count(d => d.Kind == LateDeathKind.FirstInFight), adc.LateDeaths.Count(d => d.Kind == LateDeathKind.CaughtAlone));
        var onHand = adc is { HasGold: true } ? adc.Trips.Where(t => t.OnHand is not null).ToList() : [];
        TripGoldSummary = onHand.Count == 0 ? ""
            : L.F("Gold on hand at a trip to the shop: about {0} on average; {1} of {2} with {3} or more.",
                onHand.Average(t => t.OnHand!.Value).ToString("N0", L.Culture), onHand.Count(t => t.OnHand >= AdcTrends.Plenty), onHand.Count,
                AdcTrends.Plenty.ToString("N0", L.Culture));

        // Where you died and got takedowns (kills' places, timeline version 3 on).
        DeathMap = me >= 0 && timeline.V >= 3 && match.Map is 11 or 12
            ? new DeathMapViewModel(game.Version, match.Map, report.Marks.Deaths, report.Marks.Takedowns, m => Clock(m.T))
            : null;

        // A support's bottom lane pair, as one, against theirs.
        var pairChart = support is { Partner: >= 0, EnemyBottom: >= 0 } && lane && NameOf(support.Partner) is { } partnerName && NameOf(support.EnemyBottom) is { } enemyBottom;
        ChartTitle = pairChart ? L.F("Bottom lane gold lead over {0} and {1}", NameOf(support!.EnemyBottom)!, opponentName ?? "")
            : lane && opponentName is not null ? L.F("Gold lead over {0}", opponentName) : L.T("Your team's gold lead");
        GoldPoints = timeline.Frames.Select(f =>
        {
            var lead = pairChart ? f.Gold(me) + f.Gold(support!.Partner) - f.Gold(support.EnemyBottom) - f.Gold(opponent) : Gold(f);
            var minute = f.T / 60.0;
            return new TrendPoint(minute, lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(lead)));
        }).ToList();
        // Key moments (the Rift), listed under the chart and marked on it; ARAM marks its towers instead.
        Moments = new KeyMomentsViewModel(isAram ? [] : report.Moments.Select(m => new KeyMomentViewModel(m, NameOf)).ToList());
        GoldMarkers = aram?.Buildings.Select(b => new TrendMarker(b.T / 60.0, b.Ours, b.Inhibitor)).ToList()
            ?? Moments.Items.Select(m => m.Marker).ToList();
        Objectives = isAram ? [] : Core.Rules.Objectives.ForGame(match, me, report.Epics).Select(o => new GameObjectiveViewModel(o)).ToList();
        var events = GameEvents.For(match, timeline, me, MainWindowViewModel.IsLegendary(game));
        EventRows = TimelineRows(game, match, events, NameOf);
        Purse = PurseViewModel.For(game, match, timeline, me, opponent, opponentName, events, NameOf);
        // The Rift: where you spent your time, how much of the farm you took, and where your gold came from, beside your lane opponent.
        if (!isAram && report.Time is { Samples.Count: > 0 } time)
            MapTime = new MapTimeViewModel(game.Version, new MapTimeTrends([(time, lane ? report.OpponentTime : null, match.Players[me].Win)], blueSide: false),
                opponentName, opponentName, false);
        if (!isAram && report.Farm is { } farm)
        {
            var mine = farm.Phases.Select(p => p.Share).ToList();
            FarmRows = CsEfficiencyRows.Rows(mine, lane ? report.OpponentFarm?.Phases.Select(p => p.Share).ToList() : null, opponentName);
            FarmSummary = CsEfficiencyRows.Summary(mine, farm.IsJungle);
            FarmCaption = CsEfficiencyRows.Caption(farm.IsJungle);
        }
        if (!isAram && report.Gold is { Earned: > 0 } earned)
            GoldSources = new GoldSourcesViewModel(s => earned[s], lane && report.OpponentGold is { } theirGold ? s => theirGold[s] : null, opponentName, opponentName, 1, earned.FromRiot ? 1 : 0);
        Duration = Math.Max(60, match.Duration);
        if (aram is not null)
        {
            AramJobText = aram.Jobs.Count == 0 ? L.T("Your job: none in particular; a teammate led in each.")
                : L.F("Your job: {0}.", string.Join(" · ", aram.Jobs.Select(JobText)));
            AramCompText = L.F("Your team: {0}", CompText(aram.MyComp));
            AramTheirCompText = L.F("Their team: {0}", CompText(aram.TheirComp));
            AramFightSummary = aram.Fights.Count == 0 ? L.T("No teamfights: no two kills came within 20 seconds of each other.")
                : L.F("Won {0} of {1}, in on {2}.", aram.FightsWon, L.P("{0} fight", "{0} fights", aram.Fights.Count), aram.FightsIn);
            AramFights = aram.Fights.Select(f =>
            {
                var you = new List<string>();
                if (f.MyKills > 0) you.Add(L.P("{0} kill", "{0} kills", f.MyKills));
                if (f.MyAssists > 0) you.Add(L.P("{0} assist", "{0} assists", f.MyAssists));
                if (f.Died) you.Add(L.T("you died"));
                return new TimelineFightViewModel(f.From == f.To ? Clock(f.From) : L.F("{0}–{1}", Clock(f.From), Clock(f.To)),
                    L.F("{0}–{1}", f.OurKills, f.TheirKills), f.Won ? L.T("Won") : f.Lost ? L.T("Lost") : L.T("Even"),
                    Palette.Hex(f.Won ? Palette.Good : f.Lost ? Palette.Bad : Palette.Muted),
                    you.Count == 0 ? L.T("not in it") : string.Join(" · ", you));
            }).ToList();
        }
        else
        {
            AramJobText = AramCompText = AramTheirCompText = AramFightSummary = "";
            AramFights = [];
        }
        MinuteFormat = m => L.F("{0}m", Math.Round(m).ToString(L.Culture));
        GoldFormat = Signed;

        // Skill order: Q W E R in the order they were levelled.
        Skills = timeline.Events.Where(e => e.K == "skill" && e.P == me && e.Slot is >= 1 and <= 4)
            .OrderBy(e => e.T).Take(18)
            .Select((e, i) => new TimelineSkillViewModel(i + 1, SkillLetters[e.Slot], e.Slot == 4))
            .ToList();

        // Purchases, an undo taking back the buy it undid; shopping trips (buys within a minute of each other) together.
        // Potions, wards and trinkets are left out: they're not the build.
        var bought = new List<RiotTimelineEvent>();
        foreach (var e in timeline.Events.Where(e => e.P == me).OrderBy(e => e.T))
        {
            if (e.K == "buy") bought.Add(e);
            else if (e.K == "undo" && bought.FindLastIndex(b => b.Item == e.Item) is var i and >= 0) bought.RemoveAt(i);
        }
        var trips = new List<TimelineTripViewModel>();
        List<GameIconViewModel>? current = null;
        var last = int.MinValue;
        foreach (var b in bought)
        {
            if (game.Item(b.Item.ToString(CultureInfo.InvariantCulture)) is not { } item || item.Tier is ItemTier.Consumable or ItemTier.Trinket) continue;
            if (current is null || b.T - last > 60)
            {
                current = [];
                // The ADC: the gold on hand as the trip began (from the minute figures).
                var gold = adc is { HasGold: true } && b.T >= AdcReport.StartSeconds && AdcReport.OnHand(timeline, me, b.T) is { } had
                    ? L.F("~{0} g", had.ToString("N0", L.Culture)) : "";
                trips.Add(new TimelineTripViewModel(TimeSpan.FromSeconds(b.T).ToString(@"m\:ss", CultureInfo.InvariantCulture), current, gold));
            }
            current.Add(new GameIconViewModel(AssetUrls.Item(game.Version, item.Id), item.Name));
            last = b.T;
        }
        Trips = trips;
    }

    public LaneReport Report { get; }
    /// <summary>Top or mid with a lane opponent: the lane duel and the plates.</summary>
    public bool IsDuel { get; }
    public string DuelSummary { get; }
    public IReadOnlyList<TimelineRoamViewModel> DuelKills { get; }
    public bool HasDuelKills => DuelKills.Count > 0;
    public IReadOnlyList<TimelineRoamViewModel> Plates { get; }
    /// <summary>The timeline has plates (version 5), so none in the list means none fell.</summary>
    public bool HasPlateTimeline { get; }
    public bool HasPlates => Plates.Count > 0;
    /// <summary>Mid, with places in the timeline: roams and helping the jungler.</summary>
    public bool IsMid { get; }
    public string MidRoamSummary { get; }
    public IReadOnlyList<TimelineRoamViewModel> MidRoams { get; }
    public IReadOnlyList<TimelineSetupViewModel> JungleHelp { get; }
    public bool HasJungleHelp => JungleHelp.Count > 0;
    /// <summary>The ADC: deaths after laning, and the gold on hand at trips.</summary>
    public bool IsAdc { get; }
    public string LateDeathSummary { get; }
    public IReadOnlyList<TimelineDeathViewModel> LateDeaths { get; }
    public bool HasLateDeaths => LateDeaths.Count > 0;
    public string TripGoldSummary { get; }
    public bool HasTripGold => TripGoldSummary.Length > 0;
    public bool IsJungle { get; }
    public string GankSummary { get; }
    public string TheirGankSummary { get; }
    public bool HasTheirGanks => TheirGankSummary.Length > 0;
    public IReadOnlyList<TimelineRoamViewModel> Ganks { get; }
    public bool HasGanks => Ganks.Count > 0;
    public IReadOnlyList<TimelineSetupViewModel> Epics { get; }
    public bool HasEpics => Epics.Count > 0;
    public DeathMapViewModel? DeathMap { get; }
    public bool HasDeathMap => DeathMap is not null;
    public AramReport? Aram { get; }
    public bool IsAram => Aram is not null;
    public string AramJobText { get; }
    public string AramCompText { get; }
    public string AramTheirCompText { get; }
    public string AramFightSummary { get; }
    public IReadOnlyList<TimelineFightViewModel> AramFights { get; }
    public bool HasAramFights => AramFights.Count > 0;
    /// <summary>Towers and inhibitors falling (in ARAM), or the key moments (on the Rift), on the gold chart.</summary>
    public IReadOnlyList<TrendMarker> GoldMarkers { get; }
    /// <summary>The game's turning points, under the gold chart.</summary>
    /// <summary>The game on one time axis: your kills, deaths, objectives, items and ultimate levels.</summary>
    public IReadOnlyList<EventRow> EventRows { get; }
    public bool HasEventRows => EventRows.Any(r => r.Marks.Count > 0);
    /// <summary>Your gold on hand through the game (timeline version 5).</summary>
    public PurseViewModel? Purse { get; }
    public bool HasPurse => Purse is not null;
    /// <summary>Where you were at each minute mark, beside your lane opponent (the Rift, timeline version 3 on).</summary>
    public MapTimeViewModel? MapTime { get; }
    public bool HasMapTime => MapTime is not null;
    /// <summary>How much of one lane's minions (or your side's camps) you took, by phase; not for supports.</summary>
    public IReadOnlyList<RowBarItem> FarmRows { get; } = [];
    public bool HasFarm => FarmRows.Count > 0;
    public string FarmSummary { get; } = "";
    public string FarmCaption { get; } = "";
    /// <summary>Where your gold came from, beside your lane opponent's.</summary>
    public GoldSourcesViewModel? GoldSources { get; }
    public bool HasGoldSources => GoldSources is not null;
    public double Duration { get; }

    private static IReadOnlyList<EventRow> TimelineRows(GameDataSnapshot game, RiotMatch match, IReadOnlyList<GameEvent> events, Func<int, string?> name)
    {
        string Who(int player) => name(player) ?? L.T("a minion or tower");
        string Team(bool ours) => ours ? L.T("your team") : L.T("their team");
        string With(GameEvent e, string text) => e.You ? text + " · " + L.T("you were in on it") : text;
        EventMark Mark(GameEvent e) => e.Kind switch
        {
            GameEventKind.Kill => new EventMark(e.T, EventShape.Dot, true, L.F("{0} · You killed {1}", Clock(e.T), Who(e.Player))),
            GameEventKind.Assist => new EventMark(e.T, EventShape.Ring, true, L.F("{0} · Assist on {1}", Clock(e.T), Who(e.Player))),
            GameEventKind.Death => new EventMark(e.T, EventShape.Cross, false, L.F("{0} · Killed by {1}", Clock(e.T), Who(e.Player))),
            GameEventKind.Monster => new EventMark(e.T, EventShape.Diamond, e.Ours,
                With(e, L.F("{0} · {1} · {2}", Clock(e.T), MonsterText(e.Monster ?? ""), Team(e.Ours))), e.Monster is "BARON_NASHOR" or "ELDER_DRAGON" or "ATAKHAN"),
            GameEventKind.Tower => new EventMark(e.T, EventShape.Square, e.Ours, With(e, L.F("{0} · Tower · {1}", Clock(e.T), Team(e.Ours)))),
            GameEventKind.Inhibitor => new EventMark(e.T, EventShape.Square, e.Ours, With(e, L.F("{0} · Inhibitor · {1}", Clock(e.T), Team(e.Ours))), true),
            GameEventKind.Item => new EventMark(e.T, EventShape.Dot, null,
                L.F("{0} · {1}", Clock(e.T), game.Item(e.Item.ToString(CultureInfo.InvariantCulture))?.Name ?? L.T("Item"))),
            _ => new EventMark(e.T, EventShape.Triangle, null, L.F("{0} · Level {1}", Clock(e.T), e.Level)),
        };
        EventRow Row(string label, int slot, params GameEventKind[] kinds) =>
            new(label, events.Where(e => kinds.Contains(e.Kind)).Select(Mark).ToList(), slot);
        return
        [
            Row(L.T("Kills"), 0, GameEventKind.Kill, GameEventKind.Assist),
            Row(L.T("Deaths"), 0, GameEventKind.Death),
            Row(L.T("Objectives"), 0, GameEventKind.Monster, GameEventKind.Tower, GameEventKind.Inhibitor),
            Row(L.T("Items"), 0, GameEventKind.Item),
            Row(L.T("Levels"), 2, GameEventKind.Level),
        ];
    }

    public KeyMomentsViewModel Moments { get; }
    public bool HasMoments => Moments.Items.Count > 0;
    /// <summary>A line for each objective taken: dragons, grubs, Herald, Baron, Atakhan.</summary>
    public IReadOnlyList<GameObjectiveViewModel> Objectives { get; }
    public bool HasObjectives => Objectives.Count > 0;
    /// <summary>You played support: the CS figures give way to the support's.</summary>
    public bool IsSupport { get; }
    /// <summary>A support game whose timeline has positions and wards (version 3).</summary>
    public bool HasSupportPlaces { get; }
    public string RoamSummary { get; }
    public IReadOnlyList<TimelineRoamViewModel> Roams { get; }
    public IReadOnlyList<TimelineDeathViewModel> CaughtOut { get; }
    public bool HasCaughtOut => CaughtOut.Count > 0;
    public IReadOnlyList<TimelineSetupViewModel> Setups { get; }
    public bool HasSetups => Setups.Count > 0;
    public double CsMinSpan { get; }
    public IReadOnlyList<TimelineStatViewModel> Stats { get; }
    public bool HasStats => Stats.Count > 0;
    public string CsChartTitle { get; }
    public IReadOnlyList<TrendPoint> CsPoints { get; }
    public bool HasCsChart => CsPoints.Count > 1;
    public Func<double, string> CsFormat { get; }
    public bool ShowEarly { get; }
    public string EarlySummary { get; }
    public IReadOnlyList<TimelineDeathViewModel> EarlyDeaths { get; }
    public bool HasEarlyDeaths => EarlyDeaths.Count > 0;
    public IReadOnlyList<TimelineFirstViewModel> Firsts { get; }
    public bool HasFirsts => Firsts.Count > 0;
    public string ChartTitle { get; }
    public IReadOnlyList<TrendPoint> GoldPoints { get; }
    public Func<double, string> MinuteFormat { get; }
    public Func<double, string> GoldFormat { get; }
    public IReadOnlyList<TimelineSkillViewModel> Skills { get; }
    public bool HasSkills => Skills.Count > 0;
    public IReadOnlyList<TimelineTripViewModel> Trips { get; }
    public bool HasTrips => Trips.Count > 0;

    /// <summary>"6:30".</summary>
    internal static string Clock(int seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    internal static string CauseText(EarlyDeathCause cause) => cause switch
    {
        EarlyDeathCause.Lane => L.T("In lane"),
        EarlyDeathCause.Jungler => L.T("Jungle gank"),
        EarlyDeathCause.Roam => L.T("Roam or skirmish"),
        _ => L.T("Tower or minions"),
    };

    internal static string MonsterText(string monster) => monster switch
    {
        "DRAGON" => L.T("Dragon"),
        "RIFTHERALD" => L.T("Rift Herald"),
        "HORDE" => L.T("Void Grubs"),
        "BARON_NASHOR" => L.T("Baron Nashor"),
        "ATAKHAN" => L.T("Atakhan"),
        "ELDER_DRAGON" => L.T("Elder Dragon"),
        _ => monster,
    };

    internal static string FirstText(FirstKind kind) => kind switch
    {
        FirstKind.Blood => L.T("First blood"),
        FirstKind.Dragon => L.T("First dragon"),
        FirstKind.Herald => L.T("First Rift Herald"),
        FirstKind.Grubs => L.T("First Void Grubs"),
        _ => L.T("First tower"),
    };

    internal static string LaneText(RiftLane lane) => lane switch
    {
        RiftLane.Top => L.T("Top"),
        RiftLane.Mid => L.T("Mid"),
        _ => L.T("Bot"),
    };

    internal static string JobText(AramJob job) => job switch
    {
        AramJob.Carry => L.T("Carry (the team's most damage)"),
        AramJob.Frontline => L.T("Frontline (the team's most damage taken)"),
        AramJob.Enchanter => L.T("Enchanter (the team's most healing and shielding)"),
        _ => L.T("Playmaker (the team's most crowd control)"),
    };

    internal static string MixText(AramMix mix) => mix switch
    {
        AramMix.Physical => L.T("mostly physical damage"),
        AramMix.Magic => L.T("mostly magic damage"),
        _ => L.T("mixed damage"),
    };

    /// <summary>"Mage ×2 · Tank · Fighter · Marksman — 2 frontline, mostly magic damage (25% physical, 68% magic)".</summary>
    private static string CompText(TeamComp comp)
    {
        var classes = string.Join(" · ", comp.Classes.Where(c => c.Value > 0).OrderByDescending(c => c.Value)
            .Select(c => c.Value > 1 ? L.F("{0} ×{1}", L.T(c.Key), c.Value) : L.T(c.Key)));
        var frontline = comp.Frontline == 0 ? L.T("no frontline") : L.P("{0} frontline", "{0} frontline", comp.Frontline);
        var parts = new List<string> { frontline };
        if (comp.Physical + comp.Magic > 0)
            parts.Add(L.F("{0} ({1} physical, {2} magic)", MixText(comp.Mix), comp.Physical.ToString("P0", L.Culture), comp.Magic.ToString("P0", L.Culture)));
        return (classes.Length > 0 ? classes + " — " : "") + string.Join(", ", parts);
    }

    private static IEnumerable<TimelineStatViewModel> AramStats(AramReport aram, int players)
    {
        TimelineStatViewModel Share(string label, AramShare share) => new(label, share.Share.ToString("P0", L.Culture),
            L.F("#{0} of {1}", share.Rank, players), Palette.Hex(share.Rank <= 2 ? Palette.Good : share.Rank >= players - 1 ? Palette.Bad : Palette.Muted));
        yield return Share(L.T("Share of team damage"), aram.Damage);
        yield return Share(L.T("Share of damage taken"), aram.Taken);
        if (aram.HealShield > 0) yield return Share(L.T("Share of healing and shielding"), aram.Healing);
        if (aram.CcSeconds > 0) yield return Share(L.T("Share of crowd control"), aram.CrowdControl);
        if (aram.Buildings.Count > 0)
        {
            var towers = aram.TowersTaken - aram.TowersLost;
            yield return new TimelineStatViewModel(L.T("Towers"), L.F("{0}–{1}", aram.TowersTaken, aram.TowersLost),
                aram.InhibitorsTaken + aram.InhibitorsLost > 0 ? L.F("inhibitors {0}–{1}", aram.InhibitorsTaken, aram.InhibitorsLost) : "",
                Palette.Hex(towers > 0 ? Palette.Good : towers < 0 ? Palette.Bad : Palette.Muted));
        }
        TimelineStatViewModel? Item(string label, int? mine, double? others)
        {
            if (mine is not { } at) return null;
            if (others is not { } avg) return new TimelineStatViewModel(label, Clock(at), "", Palette.Hex(Palette.Muted));
            var lead = (int)Math.Round(avg - at);
            return new TimelineStatViewModel(label, L.F("{0} vs {1}", Clock(at), Clock((int)Math.Round(avg))),
                lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
                Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted), at, avg, LowerIsBetter: true);
        }
        if (Item(L.T("First legendary item"), aram.MyItems.First, aram.OthersItems.First) is { } first) yield return first;
        if (Item(L.T("Second legendary item"), aram.MyItems.Second, aram.OthersItems.Second) is { } second) yield return second;
        yield return new TimelineStatViewModel(L.T("Time dead"), Clock(aram.TimeDead), aram.TimeDeadShare.ToString("P0", L.Culture), Palette.Hex(Palette.Muted));
        if (aram.HasAramStats)
        {
            yield return new TimelineStatViewModel(L.T("Snowball hits"), aram.Snowballs.ToString(L.Culture), "", Palette.Hex(Palette.Muted));
            if (aram.Poros > 0) yield return new TimelineStatViewModel(L.T("Poro explosions"), aram.Poros.ToString(L.Culture), "", Palette.Hex(Palette.Muted));
        }
    }

    /// <summary>"First legendary item: 14:10 vs 15:02 (0:52 sooner)".</summary>
    private static TimelineStatViewModel? ItemStat(string label, int? mine, int? theirs)
    {
        if (mine is not { } at) return null;
        if (theirs is not { } other) return new TimelineStatViewModel(label, Clock(at), "", Palette.Hex(Palette.Muted));
        var lead = other - at;
        return new TimelineStatViewModel(label, L.F("{0} vs {1}", Clock(at), Clock(other)),
            lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
            Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted), at, other, LowerIsBetter: true);
    }

    internal static string Signed(double value) =>
        (value > 0 ? "+" : value < 0 ? "−" : "") + Math.Abs(Math.Round(value)).ToString("N0", L.Culture);

    private static TimelineStatViewModel Stat(string label, int you, int? them, bool gold)
    {
        string Number(int v) => v.ToString(gold ? "N0" : "0", L.Culture);
        if (them is not { } t) return new TimelineStatViewModel(label, Number(you), "", Palette.Hex(Palette.Muted));
        var diff = you - t;
        return new TimelineStatViewModel(label, L.F("{0} vs {1}", Number(you), Number(t)), Signed(diff),
            Palette.Hex(diff > 0 ? Palette.Good : diff < 0 ? Palette.Bad : Palette.Muted), you, t);
    }
}

/// <summary>An ARAM teamfight: "12:40–13:05 · 4–1 Won · 2 kills · 1 assist".</summary>
public sealed record TimelineFightViewModel(string TimeText, string ScoreText, string ResultText, IBrush ResultBrush, string YouText);

/// <summary>"CS at 10: 82 vs 71 (+11)".</summary>
/// <param name="Mine">Your number for the lead bar (NaN: no bar).</param>
/// <param name="LowerIsBetter">Times (sooner is ahead) and time dead.</param>
public sealed record TimelineStatViewModel(string Label, string Value, string Difference, IBrush DifferenceBrush,
    double Mine = double.NaN, double Theirs = double.NaN, bool LowerIsBetter = false)
{
    public bool HasDifference => Difference.Length > 0;
    public bool HasBar => double.IsFinite(Mine) && double.IsFinite(Theirs);
}

/// <summary>A death before 14 minutes: when, why ("Jungle gank"), and the enemies in on it.</summary>
public sealed record TimelineDeathViewModel(string TimeText, string CauseText, IReadOnlyList<GameIconViewModel> By);

/// <summary>"First dragon · 7:00 · Your team", and whether you were in on it.</summary>
public sealed record TimelineFirstViewModel(string Label, string TimeText, string TeamText, bool Involved, IBrush TeamBrush);

/// <summary>A roam: "6:00–8:00", what came of it, and a colour for how it went.</summary>
public sealed record TimelineRoamViewModel(string TimeText, string Text, IBrush Brush);

/// <summary>An epic monster: "Dragon · 6:12 · Your team", and the wards placed in the 90 s before.</summary>
public sealed record TimelineSetupViewModel(string Label, string TimeText, string TeamText, IBrush TeamBrush, string WardsText);

/// <summary>One level of the skill order.</summary>
public sealed record TimelineSkillViewModel(int Level, string Letter, bool IsUltimate);

/// <summary>A shopping trip: when, the items bought, and (the ADC) the gold on hand as it began ("~1,350 g"; else empty).</summary>
public sealed record TimelineTripViewModel(string TimeText, IReadOnlyList<GameIconViewModel> Items, string GoldText = "")
{
    public bool HasGold => GoldText.Length > 0;
}

/// <summary>A game's key moments and which one is pointed at (in the list or on the chart): -1 for none.</summary>
public sealed partial class KeyMomentsViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public KeyMomentsViewModel(IReadOnlyList<KeyMomentViewModel> items)
    {
        Items = items;
        for (var i = 0; i < items.Count; i++) (items[i].Owner, items[i].Index) = (this, i);
    }

    public IReadOnlyList<KeyMomentViewModel> Items { get; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private int _hovered = -1;

    /// <summary>The moments as a list too (folded away by default: the timeline above shows them).</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(ListButtonText))]
    private bool _showList;

    public string ListButtonText => ShowList ? L.T("Hide the list") : L.T("Show as a list");

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ToggleList() => ShowList = !ShowList;

    partial void OnHoveredChanged(int value)
    {
        for (var i = 0; i < Items.Count; i++) Items[i].IsHighlighted = i == value;
    }
}

/// <summary>
/// One key moment: "24:10 · Baron Nashor · your team · you were in on it", a dot in the good or bad colour, and its mark
/// on the gold chart.
/// </summary>
public sealed partial class KeyMomentViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public KeyMomentViewModel(KeyMoment moment, Func<int, string?> name)
    {
        Moment = moment;
        string Who(int player) => name(player) ?? L.T("a minion or tower");
        var clock = GameTimelineViewModel.Clock;
        TimeText = moment.Until > moment.T && moment.Kind is MomentKind.Teamfight or MomentKind.GoldSwing
            ? L.F("{0}–{1}", clock(moment.T), clock(moment.Until)) : clock(moment.T);
        string Team(bool ours) => ours ? L.T("your team") : L.T("their team");
        string Monster() => moment.Monster switch
        {
            "DRAGON" when moment.Sub == "ELDER_DRAGON" => L.T("Elder Dragon"),
            "DRAGON" when moment.Count >= 4 => L.T("Dragon soul"),
            "DRAGON" => L.T("First dragon"),
            "HORDE" => L.T("Void Grubs"),
            "INHIBITOR" => L.T("an inhibitor"),
            { } m => GameTimelineViewModel.MonsterText(m),
            _ => "",
        };
        Text = moment.Kind switch
        {
            MomentKind.FirstBlood => L.F("First blood for {0}", Team(moment.Ours)),
            MomentKind.Multikill => moment.Count switch
            {
                3 => L.T("Your triple kill"),
                4 => L.T("Your quadra kill"),
                _ => L.T("Your penta kill"),
            },
            MomentKind.Shutdown => moment.Ours
                ? L.F("Shutdown on {0}, who had {1} kills without dying", Who(moment.Player), moment.Count)
                : L.F("{0} shut you down: you had {1} kills without dying", Who(moment.Player), moment.Count),
            MomentKind.Teamfight => (moment.OurKills > moment.TheirKills ? L.F("Fight won {0}–{1}", moment.OurKills, moment.TheirKills)
                : moment.OurKills < moment.TheirKills ? L.F("Fight lost {0}–{1}", moment.OurKills, moment.TheirKills)
                : L.F("Even fight {0}–{1}", moment.OurKills, moment.TheirKills)) + (moment.Ace ? " · " + L.T("ace") : ""),
            MomentKind.Objective => L.F("{0} · {1}", Monster(), Team(moment.Ours)),
            MomentKind.FirstTower => L.F("First tower · {0}", Team(moment.Ours)),
            MomentKind.Inhibitor => L.F("First inhibitor · {0}", Team(moment.Ours)),
            MomentKind.GoldSwing => L.F("Team gold lead {0} in {1}", GameTimelineViewModel.Signed(moment.Gold),
                L.P("{0} minute", "{0} minutes", (int)Math.Round((moment.Until - moment.T) / 60.0))),
            MomentKind.DeathBeforeObjective => L.F("You died; {0} later their team took {1}", clock(moment.Until - moment.T),
                moment.Monster == "DRAGON" && moment.Sub != "ELDER_DRAGON" ? L.T("a dragon") : Monster()),
            _ => "",
        };
        YouText = moment.Kind switch
        {
            MomentKind.Teamfight or MomentKind.Objective or MomentKind.FirstBlood => moment.You ? L.T("you were in on it") : L.T("you weren't in it"),
            _ => "",
        };
        var neutral = moment.Kind == MomentKind.Teamfight && moment.OurKills == moment.TheirKills;
        Brush = Palette.Hex(neutral ? Palette.Muted : moment.Ours ? Palette.Good : Palette.Bad);
        Marker = new TrendMarker(moment.T / 60.0, moment.Ours, moment.Strong, $"{TimeText} · {Text}" + (YouText.Length > 0 ? " · " + YouText : ""));
    }

    public KeyMoment Moment { get; }
    public string TimeText { get; }
    public string Text { get; }
    public string YouText { get; }
    public bool HasYou => YouText.Length > 0;
    public IBrush Brush { get; }
    public TrendMarker Marker { get; }
    public double DotSize => Moment.Strong ? 10 : 7;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isHighlighted;

    internal KeyMomentsViewModel? Owner { get; set; }
    internal int Index { get; set; }

    /// <summary>The pointer is on this line: its mark on the chart lights up.</summary>
    public void Point()
    {
        if (Owner is not null) Owner.Hovered = Index;
    }

    public void Leave()
    {
        if (Owner is not null && Owner.Hovered == Index) Owner.Hovered = -1;
    }
}

/// <summary>"Dragons · 3–1 · first: your team 6:12 · you in on 2, near 1".</summary>
public sealed class GameObjectiveViewModel
{
    public GameObjectiveViewModel(GameObjective o)
    {
        Label = ObjectiveName(o.Kind);
        ScoreText = L.F("{0}–{1}", o.Ours, o.Theirs);
        var parts = new List<string>();
        if (o.FirstOurs is { } firstOurs)
            parts.Add(o.FirstT is { } t
                ? (firstOurs ? L.F("first: your team, {0}", GameTimelineViewModel.Clock(t)) : L.F("first: their team, {0}", GameTimelineViewModel.Clock(t)))
                : firstOurs ? L.T("first: your team") : L.T("first: their team"));
        if (o.HasTimeline && o.Ours > 0)
            parts.Add(o.YouIn + o.YouNear == 0 ? L.T("you weren't at any of your team's")
                : o.YouNear == 0 ? L.F("you were in on {0} of your team's {1}", o.YouIn, o.Ours)
                : L.F("you were in on {0} and near {1} of your team's {2}", o.YouIn, o.YouNear, o.Ours));
        DetailText = string.Join(" · ", parts);
        ScoreBrush = Palette.Hex(o.Ours > o.Theirs ? Palette.Good : o.Ours < o.Theirs ? Palette.Bad : Palette.Muted);
    }

    public string Label { get; }
    public string ScoreText { get; }
    public string DetailText { get; }
    public IBrush ScoreBrush { get; }

    internal static string ObjectiveName(ObjectiveKind kind) => kind.Monster switch
    {
        "DRAGON" => L.T("Dragons"),
        "HORDE" => L.T("Void Grubs"),
        "RIFTHERALD" => L.T("Rift Herald"),
        "BARON_NASHOR" => L.T("Baron Nashor"),
        _ => L.T("Atakhan"),
    };
}
