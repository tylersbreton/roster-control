using RosterControl.Core.Model;

namespace RosterControl.Core.GameData;

/// <summary>A League server ("platform" in Riot's API), for the Riot account setting.</summary>
public sealed record RiotRegion(string Platform, string Name)
{
    /// <summary>Every platform Riot's API serves League from, in the order the region picker shows them.</summary>
    public static readonly IReadOnlyList<RiotRegion> All =
    [
        new("na1", "North America"), new("euw1", "Europe West"), new("eun1", "Europe Nordic & East"), new("kr", "Korea"),
        new("br1", "Brazil"), new("la1", "Latin America North"), new("la2", "Latin America South"), new("oc1", "Oceania"),
        new("jp1", "Japan"), new("tr1", "Türkiye"), new("ru", "Russia"), new("me1", "Middle East"),
        new("sg2", "Southeast Asia"), new("tw2", "Taiwan"), new("vn2", "Vietnam"),
    ];

    public static RiotRegion? Find(string? platform) => All.FirstOrDefault(r => string.Equals(r.Platform, platform, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The player's own Riot account (Settings → Riot account). <see cref="Puuid"/> is Riot's id for it.</summary>
public sealed record RiotAccount(string Platform, string Puuid, string GameName, string TagLine)
{
    public string RiotId => $"{GameName}#{TagLine}";

    /// <summary>Splits "Name#TAG" (spaces around either part are ignored); false without both parts.</summary>
    public static bool TryParseRiotId(string? text, out string name, out string tag)
    {
        name = tag = "";
        var value = text?.Trim() ?? "";
        var hash = value.LastIndexOf('#');
        if (hash <= 0 || hash == value.Length - 1) return false;
        name = value[..hash].Trim();
        tag = value[(hash + 1)..].Trim();
        return name.Length is > 0 and <= 16 && tag.Length is > 0 and <= 5;
    }
}

/// <summary>Which games a stat comes from. ARAM is kept apart: it says nothing about drafting a role on the Rift.</summary>
public enum RiotGameMode
{
    /// <summary>Summoner's Rift: ranked solo/duo, ranked flex and normal draft.</summary>
    Rift,
    Aram,
}

/// <summary>The queues the app reads (Riot queue ids).</summary>
public static class RiotQueues
{
    public const int RankedSolo = 420, RankedFlex = 440, NormalDraft = 400, Aram = 450;

    public static readonly IReadOnlyList<int> Rift = [RankedSolo, RankedFlex, NormalDraft];
    public static readonly IReadOnlyList<int> All = [RankedSolo, RankedFlex, NormalDraft, Aram];

    public static RiotGameMode? ModeOf(int queue) => queue == Aram ? RiotGameMode.Aram : Rift.Contains(queue) ? RiotGameMode.Rift : null;
}

/// <summary>One game, as the Worker keeps it (cloud/src/riot.js trimMatch, version <see cref="Format"/>). Durations are in seconds.</summary>
public sealed record RiotMatch(
    int V,
    string Id,
    string Platform,
    int Queue,
    int Map,
    string Mode,
    string Version,
    string Patch,
    long Start,
    int Duration,
    bool Remake,
    IReadOnlyList<RiotTeam> Teams,
    IReadOnlyList<RiotPlayer> Players,
    bool Surrender = false)
{
    /// <summary>
    /// The format the app asks for: 2 added each player's <see cref="RiotPlayer.Stats"/> and each team's objectives, 3
    /// support and vision figures in the stats, 4 ARAM's snowball hits and poro explosions, 5 jungle figures, 6 each rune's
    /// own numbers (<see cref="RiotRunes.Vars"/>). Games saved in an older format (2 on) are still read (the newer figures
    /// are 0 or missing) and fetched again in the current one in the background.
    /// </summary>
    public const int Format = 6;

    /// <summary>The oldest format the app still reads.</summary>
    public const int OldestFormat = 2;

    /// <summary>Formats from <see cref="OldestFormat"/> on, newer ones too: formats only add, so a server ahead of the app breaks nothing.</summary>
    public static bool Readable(int v) => v >= OldestFormat;

    public DateTimeOffset StartedAt => DateTimeOffset.FromUnixTimeMilliseconds(Start);

    public RiotPlayer? Player(string puuid) => Players.FirstOrDefault(p => p.Puuid == puuid);
}

/// <summary>
/// A team: result, bans, and <see cref="Objectives"/> by Riot's name (baron, champion, dragon, horde, inhibitor,
/// riftHerald, tower, atakhan): whether they took the first, and how many.
/// </summary>
public sealed record RiotTeam(int Id, bool Win, IReadOnlyList<int> Bans, IReadOnlyDictionary<string, RiotObjective>? Objectives = null)
{
    public RiotObjective Objective(string name) => Objectives?.GetValueOrDefault(name) ?? new RiotObjective(false, 0);
}

public sealed record RiotObjective(bool First, int Kills);

/// <summary>
/// The rest of a player's line (format 2): multikills, firsts, vision, objectives, kinds of damage, a few of Riot's
/// "challenges"; and (format 3) support and vision figures: control wards placed, healing on teammates, allies saved
/// from death, the support quest done in time, vision score a minute and against the lane opponent, control ward
/// coverage of the river and the enemy half, wards taken down, enemies immobilized, effective healing and shielding;
/// (format 4) ARAM's snowball (Mark) hits and poro explosions; and (format 5) the jungle: camps taken on your side and
/// theirs, jungle CS at 10, buffs and epic monsters stolen, scuttle crabs (and the first ones), epic monsters taken
/// within 30 s of spawning, early kills on laners as a jungler, and dragon, Rift Herald, Baron and Void Grub takedowns.
/// </summary>
public sealed record RiotPlayerStats(
    int DoubleKills = 0, int TripleKills = 0, int QuadraKills = 0, int PentaKills = 0, int LargestMultiKill = 0, int LargestKillingSpree = 0,
    bool FirstBlood = false, bool FirstBloodAssist = false, bool FirstTower = false,
    int WardsPlaced = 0, int WardsKilled = 0, int ControlWards = 0, int TimeDead = 0, int ObjectiveDamage = 0, int TurretDamage = 0,
    int Turrets = 0, int Dragons = 0, int Barons = 0, int Stolen = 0, int Heal = 0, int Shield = 0, int Cc = 0, int Mitigated = 0,
    int Physical = 0, int Magic = 0, int TrueDamage = 0, int LaneCs = 0, int JungleCs = 0, int GoldSpent = 0, int Xp = 0,
    double KillParticipation = 0, double DamageShare = 0, int SoloKills = 0, int CsAt10 = 0, double MaxCsLead = 0, double LaneLead = 0,
    int SkillshotsHit = 0, int SkillshotsDodged = 0,
    int ControlWardsPlaced = 0, int HealOnTeammates = 0, int Saves = 0, bool QuestInTime = false, double VisionPerMinute = 0,
    double VisionAdvantage = 0, double ControlCoverage = 0, int WardTakedowns = 0, int Immobilizations = 0, int HealShield = 0,
    int Snowballs = 0, int Poros = 0,
    int AllyJungle = 0, int EnemyJungle = 0, int JungleCsAt10 = 0, int BuffsStolen = 0, int Scuttles = 0, int FirstScuttles = 0, int EpicSteals = 0,
    int EpicOnSpawn = 0, int EarlyGankKills = 0, int DragonTakedowns = 0, int HeraldTakedowns = 0, int BaronTakedowns = 0, int Grubs = 0);

/// <param name="Vars">
/// Format 6: each rune's own numbers (Riot's var1-3), in the order of <see cref="Perks"/>: what the client's post-game Runes
/// tab shows, such as Electrocute's damage or First Strike's damage and gold (<see cref="Rules.RuneStats"/> labels them).
/// Null in games saved before.
/// </param>
public sealed record RiotRunes(int Primary, int Secondary, IReadOnlyList<int> Perks, IReadOnlyList<int> Shards, IReadOnlyList<IReadOnlyList<double>>? Vars = null)
{
    /// <summary>The rune's three numbers, or null when the game has none for it.</summary>
    public IReadOnlyList<double>? VarsOf(int perk)
    {
        if (Vars is null) return null;
        for (var i = 0; i < Perks.Count && i < Vars.Count; i++)
            if (Perks[i] == perk) return Vars[i];
        return null;
    }
}

/// <summary>
/// One player in a game: their Riot ID as of that game, champion (Riot's numeric key), role and result.
/// <see cref="Removed"/>: the player asked to have their Riot ID taken out of the stored games (docs/privacy/), so
/// <see cref="Puuid"/>, <see cref="Name"/> and <see cref="Tag"/> are empty; the rest of their line stays.
/// </summary>
public sealed record RiotPlayer(
    string Puuid,
    string Name,
    string Tag,
    int Team,
    string? Position,
    int Champion,
    bool Win,
    int Kills,
    int Deaths,
    int Assists,
    int Level,
    int Cs,
    int Gold,
    int Damage,
    int Taken,
    int Vision,
    IReadOnlyList<int> Items,
    IReadOnlyList<int> Spells,
    RiotRunes? Runes,
    bool Removed = false,
    RiotPlayerStats? Stats = null)
{
    /// <summary>The role, as the app's <see cref="Model.Position"/>; null in ARAM or when Riot couldn't tell.</summary>
    public Position? Role => Position switch
    {
        "TOP" => Model.Position.Top,
        "JUNGLE" => Model.Position.Jungle,
        "MIDDLE" => Model.Position.Middle,
        "BOTTOM" => Model.Position.Bottom,
        "UTILITY" => Model.Position.Support,
        _ => null,
    };
}

/// <summary>
/// A game's timeline, as the Worker keeps it (cloud/src/riot.js trimTimeline, version 1 to 6), fetched in the background
/// for the lane report and when the game is opened. Players are numbered 0-9 in <see cref="RiotMatch.Players"/>' order; times are seconds from the start.
/// </summary>
public sealed record RiotTimeline(int V, string Id, IReadOnlyList<RiotTimelineFrame> Frames, IReadOnlyList<RiotTimelineEvent> Events)
{
    /// <summary>The frame at or just before a time (frames are a minute apart).</summary>
    public RiotTimelineFrame? At(int seconds) => Frames.LastOrDefault(f => f.T <= seconds + 30);
}

/// <summary>
/// Each player's [gold, CS, XP, level] at <see cref="T"/>, from version 3 their map position [x, y] (0, 0 when unknown),
/// from version 4 their jungle CS (CS counts it too), and from version 5 the gold they had on hand.
/// </summary>
public sealed record RiotTimelineFrame(int T, IReadOnlyList<IReadOnlyList<int>> P)
{
    private int Value(int player, int index) => player >= 0 && player < P.Count && P[player].Count > index ? P[player][index] : 0;
    public int Gold(int player) => Value(player, 0);
    public int Cs(int player) => Value(player, 1);
    public int Xp(int player) => Value(player, 2);
    public int Level(int player) => Value(player, 3);
    public int X(int player) => Value(player, 4);
    public int Y(int player) => Value(player, 5);
    /// <summary>Jungle CS (version 4); before that, all CS (most of a jungler's is from camps).</summary>
    public int JungleCs(int player) => P.Count > player && player >= 0 && P[player].Count > 6 ? P[player][6] : Cs(player);
    public bool HasPlace(int player) => X(player) != 0 || Y(player) != 0;
    /// <summary>Gold on hand, not yet spent (version 5); null before.</summary>
    public int? OnHand(int player) => P.Count > player && player >= 0 && P[player].Count > 7 ? P[player][7] : null;
}

/// <summary>
/// One timeline event. <see cref="K"/>: "buy", "sell", "undo" (<see cref="Item"/>), "skill" (<see cref="Slot"/> 1-4 for
/// Q W E R), "kill" (<see cref="P"/> killed <see cref="Victim"/>), "monster" (<see cref="Monster"/>: DRAGON,
/// BARON_NASHOR, RIFTHERALD, HORDE…), "building" (<see cref="Team"/> lost it), from timeline version 2 "level"
/// (<see cref="P"/> reached <see cref="Level"/>), and from version 3 "ward" and "unward" (<see cref="P"/> placed or
/// destroyed a <see cref="Ward"/>: trinket, sight, control, blue) and "gone" (a support quest <see cref="Item"/>
/// upgraded); kills then carry their place (<see cref="X"/>, <see cref="Y"/>), and from version 4 epic monsters carry
/// theirs and who helped (<see cref="Assists"/>), and from version 5 "plate" (<see cref="Team"/> lost a turret plate in
/// <see cref="Lane"/>: TOP_LANE, MID_LANE, BOT_LANE; <see cref="P"/> took it), and from version 6 Riot's gold for a kill
/// (<see cref="Bounty"/>, and <see cref="Shutdown"/> for ending a streak), an epic monster and a building (who took a building
/// in <see cref="P"/>, who helped in <see cref="Assists"/>). <see cref="P"/> is -1 when no player did it.
/// </summary>
public sealed record RiotTimelineEvent(
    int T,
    string K,
    int P = -1,
    int Item = 0,
    int After = 0,
    int Slot = 0,
    int Victim = -1,
    IReadOnlyList<int>? Assists = null,
    int Team = 0,
    string? Monster = null,
    string? Sub = null,
    string? Building = null,
    string? Lane = null,
    int Level = 0,
    string? Ward = null,
    int X = 0,
    int Y = 0,
    int Bounty = 0,
    int Shutdown = 0);

/// <summary>
/// A ranked queue's standing (RANKED_SOLO_5x5, RANKED_FLEX_SR). The flags come only with other players' ranks (an opened
/// game's scoreboard): on a run of wins, 100+ games in their league, new to it, or inactive (decaying).
/// </summary>
public sealed record RiotRank(string Queue, string Tier, string Division, int Lp, int Wins, int Losses,
    bool HotStreak = false, bool Veteran = false, bool FreshBlood = false, bool Inactive = false)
{
    public const string Solo = "RANKED_SOLO_5x5", Flex = "RANKED_FLEX_SR";
}

/// <summary>Champion mastery for one champion (Riot's numeric key); <see cref="LastPlayed"/> is epoch milliseconds.</summary>
public sealed record RiotMastery(int Champion, int Level, int Points, long LastPlayed);

/// <summary>
/// The account's games and profile as last fetched. <see cref="Matches"/> are newest first; <see cref="Pending"/> is how
/// many listed games are still to be fetched (Riot's rate limit); <see cref="Error"/> is why the last refresh failed.
/// </summary>
public sealed record RiotHistory(
    RiotAccount? Account,
    IReadOnlyList<RiotMatch> Matches,
    IReadOnlyList<RiotRank> Ranks,
    IReadOnlyList<RiotMastery> Mastery,
    DateTimeOffset? CheckedAt,
    int Pending,
    string? Error)
{
    public static readonly RiotHistory Empty = new(null, [], [], [], null, 0, null);
}
