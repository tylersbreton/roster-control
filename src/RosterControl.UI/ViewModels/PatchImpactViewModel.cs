using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// One champion in Patch review's champion changes: what changed in its numbers (from the game files) and how its
/// OP.GG win, pick and ban rates moved since the last patch, in the roles you play it (else its main role).
/// </summary>
public sealed class ChampionImpact
{
    public ChampionImpact(GameDataSnapshot game, ChampionInfo champion, ChampionPatchChange? change, bool isYours, IReadOnlyList<MetaMove> moves)
    {
        ChampionId = champion.Id;
        ChampionName = champion.Name;
        PortraitUrl = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
        IsYours = isYours;
        Change = change;
        Lines = change?.Lines.Select(l => new ChangeLineRow(l, champion)).ToList() ?? [];
        Moves = moves.Select(m => new MetaMoveRow(m)).ToList();
        Drop = isYours ? moves.Where(m => m.IsBigDrop).OrderBy(m => m.WinChange).FirstOrDefault() : null;
    }

    public string ChampionId { get; }
    public string ChampionName { get; }
    public string PortraitUrl { get; }

    /// <summary>On one of your rosters.</summary>
    public bool IsYours { get; }

    public ChampionPatchChange? Change { get; }
    public IReadOnlyList<ChangeLineRow> Lines { get; }
    public bool HasLines => Lines.Count > 0;

    public ChangeDirection Overall => Change?.Overall ?? ChangeDirection.Adjusted;
    public bool IsBuff => Change is not null && Overall == ChangeDirection.Buff;
    public bool IsNerf => Change is not null && Overall == ChangeDirection.Nerf;
    public bool IsAdjusted => Change is not null && Overall == ChangeDirection.Adjusted;
    public string OverallText => Change is null ? L.T("No changes") : OverallName(Overall);
    public string OverallIcon => DirectionIcon(Overall);

    /// <summary>A champion of yours listed only for its win rate: its numbers didn't change.</summary>
    public string NoChangesText => L.T("Its numbers didn't change this patch.");

    public IReadOnlyList<MetaMoveRow> Moves { get; }
    public bool HasMoves => Moves.Count > 0;

    /// <summary>The biggest flagged win-rate drop of a champion of yours; null when none.</summary>
    public MetaMove? Drop { get; }
    public bool HasDrop => Drop is not null;
    public string DropText => Drop is { } d
        ? L.F("Win rate down {0} points in {1} since last patch", Points(-d.WinChange), d.Position.DisplayName())
        : "";

    /// <summary>Changes, or a flagged drop: what the banner counts.</summary>
    public bool NeedsALook => HasLines || HasDrop;

    internal static string OverallName(ChangeDirection d) => d switch
    {
        ChangeDirection.Buff => L.T("Buffed"),
        ChangeDirection.Nerf => L.T("Nerfed"),
        _ => L.T("Adjusted"),
    };

    internal static string DirectionIcon(ChangeDirection d) => d switch
    {
        ChangeDirection.Buff => "trending-up",
        ChangeDirection.Nerf => "trending-down",
        _ => "arrow-left-right",
    };

    internal static string Points(double fraction) => (fraction * 100).ToString("0.0", L.Culture);
}

/// <summary>One changed number: "Q · Total damage: 40/55 (+20% AP) → 35/50 (+15% AP)", with its direction.</summary>
public sealed class ChangeLineRow(PatchChangeLine line, ChampionInfo champion)
{
    public PatchChangeLine Line { get; } = line;

    public string SlotText => line.Slot switch
    {
        "" => L.T("Stats"),
        "P" => L.T("Passive"),
        var s => s,
    };

    public string Label => line.Kind switch
    {
        PatchChangeKinds.Stat => StatLabel(line.Label, champion),
        PatchChangeKinds.Cooldown => L.T("Cooldown"),
        PatchChangeKinds.Cost => L.T("Cost"),
        _ => line.Label,
    };

    public string BeforeText => Text(line.Before, line.From);
    public string AfterText => Text(line.After, line.To);
    public bool IsNew => line.Before is null && line.From is null;
    public bool IsRemoved => line.After is null && line.To is null;

    public string ChangeText => IsNew ? L.F("new: {0}", AfterText)
        : IsRemoved ? L.F("removed (was {0})", BeforeText)
        : $"{BeforeText} → {AfterText}";

    public bool IsBuff => line.Direction == ChangeDirection.Buff;
    public bool IsNerf => line.Direction == ChangeDirection.Nerf;
    public bool IsAdjusted => line.Direction == ChangeDirection.Adjusted;
    public string Icon => ChampionImpact.DirectionIcon(line.Direction);
    public string DirectionText => ChampionImpact.OverallName(line.Direction);

    private string Text(string? text, IReadOnlyList<double>? numbers)
    {
        if (numbers is { Count: > 0 })
        {
            var series = line.Kind == PatchChangeKinds.Stat
                ? string.Join("/", numbers.Select(n => Math.Round(n, 3).ToString("0.###", L.Culture)))
                : PatchDiff.Series(numbers, L.Culture);
            return line.Kind == PatchChangeKinds.Stat && line.Label == "attackSpeedPerLevel" ? series + "%" : series;
        }
        return text ?? "";
    }

    /// <summary>A base stat's name ("energy" instead of mana for champions that use it).</summary>
    internal static string StatLabel(string key, ChampionInfo champion)
    {
        var energy = string.Equals(champion.Stats?.Resource, "Energy", StringComparison.OrdinalIgnoreCase);
        return key switch
        {
            "health" => L.T("Health"),
            "healthPerLevel" => L.T("Health per level"),
            "healthRegen" => L.T("Health regen"),
            "healthRegenPerLevel" => L.T("Health regen per level"),
            "mana" => energy ? L.T("Energy") : L.T("Mana"),
            "manaPerLevel" => energy ? L.T("Energy per level") : L.T("Mana per level"),
            "manaRegen" => energy ? L.T("Energy regen") : L.T("Mana regen"),
            "manaRegenPerLevel" => energy ? L.T("Energy regen per level") : L.T("Mana regen per level"),
            "attackDamage" => L.T("Attack damage"),
            "attackDamagePerLevel" => L.T("Attack damage per level"),
            "attackSpeed" => L.T("Attack speed"),
            "attackSpeedPerLevel" => L.T("Attack speed per level"),
            "attackRange" => L.T("Attack range"),
            "armor" => L.T("Armor"),
            "armorPerLevel" => L.T("Armor per level"),
            "magicResist" => L.T("Magic resist"),
            "magicResistPerLevel" => L.T("Magic resist per level"),
            "moveSpeed" => L.T("Move speed"),
            _ => key,
        };
    }
}

/// <summary>A champion's OP.GG rates in one role, last patch → this patch so far.</summary>
public sealed class MetaMoveRow(MetaMove move)
{
    public MetaMove Move { get; } = move;
    public Position Position => move.Position;
    public string RoleIconUrl { get; } = AssetUrls.PositionIcon(move.Position);
    public string RoleName => move.Position.DisplayName();

    public string WinText => L.F("Win rate {0} → {1}", Percent(move.Before.WinRate), Percent(move.After.WinRate));
    public string WinChangeText => Signed(move.WinChange);
    public bool IsUp => move.WinChange >= 0.005;
    public bool IsDown => move.WinChange <= -0.005;
    public bool IsBigDrop => move.IsBigDrop;

    public string RatesText
    {
        get
        {
            var parts = new List<string>();
            if (move.Before.PickRate is { } p0 && move.After.PickRate is { } p1) parts.Add(L.F("pick {0} → {1}", Percent(p0), Percent(p1)));
            if (move.Before.BanRate is { } b0 && move.After.BanRate is { } b1) parts.Add(L.F("ban {0} → {1}", Percent(b0), Percent(b1)));
            return string.Join(" · ", parts);
        }
    }

    public string Tip => L.F("OP.GG Emerald+ in {0}: {1:N0} games this patch so far", RoleName, move.After.Games);

    private static string Percent(double v) => (v * 100).ToString("0.0", L.Culture) + "%";

    private static string Signed(double fraction)
    {
        var points = fraction * 100;
        return (points >= 0 ? "+" : "−") + Math.Abs(points).ToString("0.0", L.Culture);
    }
}
