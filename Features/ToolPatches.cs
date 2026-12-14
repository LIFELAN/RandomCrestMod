using System;
using System.Reflection;
using HarmonyLib;
using RandomCrestMod.Core;

// The GetBoundAttackTool overload has an out parameter; its target is resolved at runtime. The analyzer
// cannot see through that (HARMONIZE004) but Harmony applies it correctly.
#pragma warning disable HARMONIZE004

namespace RandomCrestMod;

/// <summary>Opens the substitution window so only the throw path re-rolls a tool.</summary>
[HarmonyPatch(typeof(HeroController), nameof(HeroController.GetWillThrowTool))]
internal static class GetWillThrowToolWindowPatch
{
    [HarmonyPrefix]
    private static void Prefix() => ToolPool.BeginPick();

    [HarmonyFinalizer]
    private static Exception? Finalizer(HeroController __instance, Exception? __exception, bool __result)
    {
        ToolPool.EndPick();
        if (__exception != null || (!__result && !ToolPool.HoldingRandomRod(__instance))) ToolPool.ClearSpoof();
        return __exception;
    }
}

/// <summary>Swaps the equipped attack tool for a random pool member during the throw / cast path only.</summary>
[HarmonyPatch]
internal static class GetBoundAttackToolPatch
{
    private static MethodBase TargetMethod()
    {
        return AccessTools.Method(
            typeof(ToolItemManager),
            nameof(ToolItemManager.GetBoundAttackTool),
            new[] { typeof(AttackToolBinding), typeof(ToolEquippedReadSource), typeof(AttackToolBinding).MakeByRefType() })!;
    }

    [HarmonyPostfix]
    private static void Postfix(ref AttackToolBinding usedBinding, ToolEquippedReadSource readSource, ref ToolItem? __result)
    {
        // A custom tool override (quests / the dart minigame) must keep the game's forced tool.
        if (readSource != ToolEquippedReadSource.Active || __result == null || !ToolPool.IsPicking
            || ToolItemManager.IsCustomToolOverride)
        {
            return;
        }

        if (!Gate.Crest) return;
        // The native listener may check the same binding on both press and hold.
        // Leave unrelated inputs and the player's actual slot untouched.
        var hero = HeroController.instance;
        var fishing = hero != null && hero.cState != null && ToolPool.IsFishing(hero);
        var rod = ToolPool.FishingRod(usedBinding, fishing);
        if (rod != null)
        {
            __result = rod;
            return;
        }
        if (fishing) return;

        // Deliberately equipping a rod or extractor always selects the original tool.
        if (ToolPool.IsVanillaEquip(__result))
        {
            ToolPool.ClearSpoof();
            return;
        }

        ToolItem? pick = null;
        if (Gate.Tools && __result.Type == ToolItemType.Red)
        {
            pick = ToolPool.PickRed(requireThrowPrefab: false);
        }
        else if (Gate.Spells && __result.Type == ToolItemType.Skill)
        {
            pick = ToolPool.PickSkill();
        }

        if (pick == null)
        {
            return;
        }

        // Tracked even when the pick matches the equipped tool, so the throw's bookkeeping still runs.
        ToolPool.SetSpoof(pick, usedBinding);
        __result = pick;
    }
}

/// <summary>A random tool is never equipped, so the vanilla lookup returns null. Give back the pressed binding.</summary>
[HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.GetAttackToolBinding))]
internal static class GetAttackToolBindingPatch
{
    [HarmonyPostfix]
    private static void Postfix(ToolItem tool, ref AttackToolBinding? __result)
    {
        if (Gate.Crest && !ToolItemManager.IsCustomToolOverride && ToolPool.IsSpoofed(tool))
        {
            __result = ToolPool.SpoofBinding;
        }
    }
}

/// <summary>Reports the shared capacity for every red tool while the feature is live.</summary>
[HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.GetToolStorageAmount))]
internal static class GetToolStorageAmountPatch
{
    [HarmonyPostfix]
    private static void Postfix(ToolItem tool, ref int __result)
    {
        if (ToolBudget.Active && ToolPool.UsesSharedCharges(tool))
        {
            __result = ToolBudget.Capacity;
        }
    }
}

/// <summary>
/// Custom-usage loops (Rosary Cannon's Shoot Loop, Snare Setter's charge) ask whether their tool is
/// equipped. The random tool is never equipped, so report the spoofed tool as equipped for the Active read.
/// </summary>
[HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.IsToolEquipped), new[] { typeof(ToolItem), typeof(ToolEquippedReadSource) })]
internal static class IsToolEquippedPatch
{
    [HarmonyPostfix]
    private static void Postfix(ToolItem tool, ToolEquippedReadSource readSource, ref bool __result)
    {
        if (!__result && readSource == ToolEquippedReadSource.Active && Gate.Tools && !ToolItemManager.IsCustomToolOverride && ToolPool.IsSpoofed(tool))
        {
            __result = true;
        }
    }
}

/// <summary>Refuses a red throw once the shared budget is spent, since some tools are usable when empty.</summary>
[HarmonyPatch(typeof(HeroController), "CanThrowTool", new[] { typeof(ToolItem), typeof(AttackToolBinding), typeof(bool) })]
internal static class CanThrowToolPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ToolItem tool, AttackToolBinding binding, bool reportFailure, ref bool __result)
    {
        if (ToolItemManager.IsCustomToolOverride || !ToolBudget.IsOutOfUses(tool))
        {
            return true;
        }

        __result = false;
        if (reportFailure)
        {
            ToolItemManager.ReportBoundAttackToolFailed(binding);
        }

        return false;
    }
}

/// <summary>After a tool really left the hero, reconcile the shared budget.</summary>
[HarmonyPatch(typeof(HeroController), "DidUseAttackTool")]
internal static class DidUseAttackToolPatch
{
    private static readonly AccessTools.FieldRef<HeroController, ToolItem> WillThrow =
        AccessTools.FieldRefAccess<HeroController, ToolItem>("willThrowTool");

    [HarmonyPostfix]
    private static void Postfix(HeroController __instance)
    {
        ThrowBarrage.NotifyConsumed();

        // The custom override owns the tool's own counter; do not spend the shared budget on it.
        var used = WillThrow(__instance);
        if (!ToolItemManager.IsCustomToolOverride
            && used != null && used.Type == ToolItemType.Red && ToolPool.UsesSharedCharges(used))
        {
            ToolBudget.Consume(used);
        }
    }
}

/// <summary>Drives the multi-throw barrage from the throw path.</summary>
[HarmonyPatch(typeof(HeroController), "ThrowTool")]
internal static class ThrowToolBarragePatch
{
    [HarmonyPrefix]
    private static void Prefix(HeroController __instance)
    {
        ThrowBarrage.BeforeThrow(__instance);
    }

    [HarmonyPostfix]
    private static void Postfix(HeroController __instance, bool isAutoThrow)
    {
        ThrowBarrage.AfterThrow(__instance, isAutoThrow);
    }
}

/// <summary>Expose a virtual amount at the common read/write boundary. Preserve every
/// unrelated bit of tool progress and pass native unlocks through unchanged.</summary>
[HarmonyPatch]
internal static class VirtualAmmoPatches
{
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.GetToolData))]
    [HarmonyPostfix]
    private static void Read(PlayerData __instance, string toolName, ref ToolItemsData.Data __result)
    {
        if (ToolBudget.Active && ReferenceEquals(__instance, PlayerData.instance) && ToolPool.IsSharedName(toolName))
            __result.AmountLeft = ToolBudget.BenchDepth > 0 ? ToolBudget.Capacity : ToolBudget.Left;
    }

    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetToolData))]
    [HarmonyPrefix]
    private static bool Write(PlayerData __instance, string toolName, ref ToolItemsData.Data data)
    {
        if (!ToolBudget.Active || !ReferenceEquals(__instance, PlayerData.instance) || !ToolPool.IsSharedName(toolName))
            return true;

        var real = __instance.Tools.GetData(toolName);
        // Native manual reloads and QuickCraft grant actual increments. A normal throw
        // is charged once by DidUseAttackTool, including a possible free-throw roll.
        if (data.AmountLeft > ToolBudget.Left && ToolBudget.BenchDepth == 0)
            ToolBudget.Store(data.AmountLeft);
        data.AmountLeft = real.AmountLeft;
        return data.IsUnlocked != real.IsUnlocked || data.IsHidden != real.IsHidden
            || data.HasBeenSeen != real.HasBeenSeen || data.HasBeenSelected != real.HasBeenSelected;
    }

    [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.Unlock))]
    [HarmonyPrefix]
    private static void BeginUnlock() => ToolBudget.UnlockDepth++;

    [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.Unlock))]
    [HarmonyFinalizer]
    private static Exception? EndUnlock(Exception? __exception)
    {
        ToolBudget.UnlockDepth = Math.Max(0, ToolBudget.UnlockDepth - 1);
        return __exception;
    }
}

/// <summary>At a bench the native replenisher sees shared tools as full, so it never
/// deducts currency or liquid reserves. QuickCraft retains its own rules.</summary>
[HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.TryReplenishTools))]
internal static class TryReplenishToolsPatch
{
    [HarmonyPrefix]
    private static void Prefix(ToolItemManager.ReplenishMethod method, out bool __state)
    {
        __state = method is ToolItemManager.ReplenishMethod.Bench or ToolItemManager.ReplenishMethod.BenchSilent
            && ToolBudget.Active;
        if (__state) ToolBudget.BenchDepth++;
    }

    [HarmonyPostfix]
    private static void Postfix(bool doReplenish, bool __state, ref bool __result)
    {
        if (!__state || !ToolBudget.Active || ToolBudget.Left >= ToolBudget.Capacity) return;
        __result = true;
        if (doReplenish) ToolBudget.Store(ToolBudget.Capacity);
    }

    [HarmonyFinalizer]
    private static Exception? Finalizer(bool __state, Exception? __exception)
    {
        if (__state) ToolBudget.BenchDepth = Math.Max(0, ToolBudget.BenchDepth - 1);
        return __exception;
    }
}

/// <summary>Silk skills cost one less while the feature is live (4 -> 3, or 3 -> 2 with the Flea Charm).</summary>
[HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SilkSkillCost), MethodType.Getter)]
internal static class PlayerDataSilkSkillCostPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref int __result)
    {
        if (Gate.Spells)
        {
            __result = Rules.SilkSkillCost(__result, RandomCrestModPlugin.RandomSpellSilkDiscount);
        }
    }
}

/// <summary>Save load: rebuild the pools and forget per-save state.</summary>
[HarmonyPatch(typeof(GameManager), "SetLoadedGameData", new[] { typeof(SaveGameData), typeof(int) })]
internal static class RandomToolSaveLoadedPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        Tools.OnSaveLoaded();
        RewardLedger.OnSaveLoaded();
    }
}

#pragma warning restore HARMONIZE004
