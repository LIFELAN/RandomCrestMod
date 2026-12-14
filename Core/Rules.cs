using System;
using System.Collections.Generic;

namespace RandomCrestMod.Core;

/// <summary>Flavours of the random taunt (R3 / V).</summary>
public enum TauntFlavour
{
    None = 0,
    Standard = 1,
    Beast = 2,
    Rings = 3,
}

/// <summary>
/// Every number-crunching rule of the mod. Nothing here touches Unity or the game, so the rules can
/// be unit tested in isolation (see <c>tests/CoreTests</c>) and tuned in one place.
/// </summary>
public static class Rules
{
    // The same move can enter through a slash, a wall hit, a downward stab or a sprint.
    // ATTACK is consumed by the game's ListenForAttackV2, including its own input buffer.
    public static bool IsSeafarerSequence(string? state) => state switch
    {
        "SF Hook" or "SF Alt Hook" or "SF Hook Forwards" or "SF Hook Wall" or "SF Hook Dash"
        or "SF Hook Up" or "SF Hook Down" or "SF Downstab Antic" or "SF Downstab" or "SF Downstab End"
        or "Hook Start" or "Hook To Enemy H" or "Hook To Enemy V" or "Bump Off Ground"
        or "Bump To Enemy  Y?" or "Bump Up" or "Bump Up To Corner?" or "Snap To Box?"
        or "Hooked" or "Lose Enemy" or "Drop" or "Flip Drop Dir"
        or "Tear Antic" or "Tear Shift Vertical" or "Tear Shift Horizontal" or "Shift L" or "Shift R"
        or "Tear Type?" or "Tear Regular" or "Tear Heavy" or "Tear" or "Tear End"
        or "Hook To Dash" or "Drop To Dash" or "Hook To Tool" or "Drop To Tool"
        or "Hook To Harpoon" or "Drop To Harpoon" or "Scramble Antic" or "Scramble"
        or "Jump Recoil?" or "Jump Recoil? 2" or "Jump Off" or "SF JumpCancel"
        or "To Air" or "Cancel To Brolly" or "Cancel To D Jump"
        or "SF Hook End" or "SF Hook End To FSM" => true,
        _ => false,
    };

    public static bool IsFishingTool(string? name) =>
        string.Equals(name, "Linecaster", StringComparison.OrdinalIgnoreCase);

    // Only the initial roll may hand control to the fishing FSM. Never queue a cast
    // as an automatic projectile, even if the game's prefab changes in a later patch.
    public static bool CanRollRed(string? name, bool chained) =>
        !string.IsNullOrEmpty(name) && (!chained || !IsFishingTool(name));

    // lineCasterActive starts at Caster Throw. Holding the button can query the
    // binding during charge and airborne startup, before the game sets that flag.
    public static bool IsFishingSequence(bool active, string? state) => active
        || state?.StartsWith("Caster ", StringComparison.Ordinal) == true
        || state is "Set Lure Spawn" or "Wait For Lure Landed" or "Fishing Start"
            or "Reel Vox Small" or "Reel Vox Hooked" or "Reel In" or "Linecaster Catch Small"
            or "Hook Fail" or "Unhook" or "Hook To Roar" or "Linecaster End";

    public static bool IsSharedTool(string? name) => !string.IsNullOrEmpty(name)
        && !IsFishingTool(name) && !string.Equals(name, "Extractor", StringComparison.OrdinalIgnoreCase);

    // PersistentInts defaults to zero. Encode exhausted as 1 so reloading cannot refill a spent pool.
    public static int RemainingUses(int stored, int capacity) =>
        stored <= 0 ? capacity : Math.Min(stored - 1, capacity);

    public const int MinUsesPerBench = 1;
    public const float PouchCapacityStep = 0.25f;

    public const float FreeThrowPerTool = 0.02f;
    public const float FreeThrowCurveclawBonus = 0.02f;
    public const float FreeThrowCap = 0.4f;

    public const float SpellRefundPerSkill = 0.03f;

    public const int ShardsPerPouchUpgrade = 800;

    public const int CursedRosariesPerSilk = 10;

    public const int TauntShardCost = 80;
    public const int TauntStandardRosaryMax = 50;
    public const int TauntBeastRosaries = 60;
    public const int TauntRingsRosaries = 80;

    /// <summary>Shared tool budget at a bench: base scaled by 25% per Tool Pouch level, rounded.</summary>
    public static int UsesPerBench(int baseUses, int pouchLevel)
    {
        var baseValue = Math.Max(MinUsesPerBench, baseUses);
        var scaled = baseValue * (1f + PouchCapacityStep * Math.Max(0, pouchLevel));
        return Math.Max(MinUsesPerBench, (int)Math.Floor(scaled + 0.5f));
    }

    /// <summary>Extra throws per press. Requires the Hornet Statuette; Tool Pouch and Quick Sling add one each.</summary>
    public static int ExtraThrows(bool statueHeld, int pouchLevel, bool quickSling)
    {
        if (!statueHeld)
        {
            return 0;
        }

        return Math.Max(0, pouchLevel) + (quickSling ? 1 : 0);
    }

    /// <summary>Chance that a throw costs no shared use: 2% per collected red tool, +2% for the Curvesickle, capped.</summary>
    public static float FreeThrowChance(int collectedRedTools, bool curveclawUpgraded)
    {
        var chance = Math.Max(0, collectedRedTools) * FreeThrowPerTool;
        if (curveclawUpgraded)
        {
            chance += FreeThrowCurveclawBonus;
        }

        return Math.Min(FreeThrowCap, chance);
    }

    /// <summary>Chance that the first silk spend of a random skill cast is refunded: 3% per collected skill.</summary>
    public static float SpellRefundChance(int collectedSkills)
    {
        return Math.Max(0, collectedSkills) * SpellRefundPerSkill;
    }

    /// <summary>Silk cost of a skill after the mod's discount; never below 1.</summary>
    public static int SilkSkillCost(int vanillaCost, int discount)
    {
        return Math.Max(1, vanillaCost - discount);
    }

    public static int ShardsForPouchUpgrades(int gainedLevels)
    {
        return Math.Max(0, gainedLevels) * ShardsPerPouchUpgrade;
    }

    public static int CursedRosaries(int silkTaken)
    {
        return Math.Max(0, silkTaken) * CursedRosariesPerSilk;
    }

    /// <summary>Maps a uniform roll in [0, 1) to a taunt flavour: Standard 80%, Beast 14%, Rings 6%.</summary>
    public static TauntFlavour RollTaunt(float roll)
    {
        if (roll < 0.80f)
        {
            return TauntFlavour.Standard;
        }

        return roll < 0.94f ? TauntFlavour.Beast : TauntFlavour.Rings;
    }

    /// <summary>Rosaries a completed taunt pays out. <paramref name="standardRoll"/> is used for Standard only.</summary>
    public static int TauntRosaries(TauntFlavour flavour, int standardRoll)
    {
        switch (flavour)
        {
            case TauntFlavour.Beast:
                return TauntBeastRosaries;
            case TauntFlavour.Rings:
                return TauntRingsRosaries;
            default:
                return Math.Min(TauntStandardRosaryMax, Math.Max(0, standardRoll));
        }
    }

    /// <summary>A taunt only converts shards when it played to its end and the player can afford the cost.</summary>
    public static bool CanOfferTaunt(bool completed, int shardsHeld)
    {
        return completed && shardsHeld >= TauntShardCost;
    }
}

/// <summary>Repairs only the two entries owned by Chaos in the current game dictionary.</summary>
internal static class CrestText
{
    internal const string Sheet = "Tools";
    internal const string NameKey = "CREST_RANDOMCREST_NAME";
    internal const string DescKey = "CREST_RANDOMCREST_DESC";

    internal static bool Restore(Dictionary<string, Dictionary<string, string>>? sheets, bool chinese)
    {
        if (sheets == null) return false;
        if (!sheets.TryGetValue(Sheet, out var entries) || entries == null)
        {
            entries = new Dictionary<string, string>();
            sheets[Sheet] = entries;
        }

        var name = chinese ? "纷乱" : "Chaos";
        var description = chinese ? "你永远不知道下一秒会发生什么。" : "You never know what will happen next.";
        var fixName = !entries.TryGetValue(NameKey, out var currentName) || currentName != name;
        var fixDescription = !entries.TryGetValue(DescKey, out var currentDescription) || currentDescription != description;
        if (fixName) entries[NameKey] = name;
        if (fixDescription) entries[DescKey] = description;
        return fixName || fixDescription;
    }
}
