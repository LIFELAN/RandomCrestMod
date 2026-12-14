using GlobalSettings;
using HarmonyLib;
using HutongGames.PlayMaker.Actions;
using RandomCrestMod.Core;
using UnityEngine;

namespace RandomCrestMod;

/// <summary>
/// The crest spoof while the config lease is held. Kept as two narrow hooks: the global
/// <c>ToolCrest.IsEquipped</c> getter (for code that reads it directly) and the PlayMaker
/// <c>CheckIfCrestEquipped</c> action (whose tiny getter Mono may inline past the first hook).
/// </summary>
[HarmonyPatch]
internal static class QuietSwapPatches
{
    /// <summary>
    /// Swallows "HC CONFIG UPDATED" only during a quiet swap. That event globally cancels the Sprint FSM,
    /// so letting it through mid-sprint strands the hero, which then runs out of the scene.
    /// </summary>
    [HarmonyPatch(typeof(FSMUtility), nameof(FSMUtility.SendEventToGameObject), new[] { typeof(GameObject), typeof(string), typeof(bool) })]
    [HarmonyPrefix]
    private static bool SendEventToGameObject_Prefix(GameObject go, string eventName)
    {
        if (eventName != "HC CONFIG UPDATED")
        {
            return true;
        }

        var hero = HeroController.instance;
        if (hero == null || go != hero.gameObject) return true;
        // Attack refreshes the real config before the random attack postfix runs.
        // Protect this one native refresh as well as our own swaps.
        if (!ConfigLease.Quiet && !(Attacks.Requested && ConfigLease.IsHeld
            && ConfigPool.ShouldSwapQuietly(hero))) return true;
        var cs = hero.cState;
        RandomCrestModPlugin.LogDiag(
            "[QuietSwap] swallowed HC CONFIG UPDATED "
            + $"(nailCharging={(cs != null && cs.nailCharging)} "
            + $"transitioning={(cs != null && cs.transitioning)}).");
        return false;
    }
}

[HarmonyPatch]
internal static class SpoofPatches
{
    [HarmonyPatch(typeof(ToolCrest), nameof(ToolCrest.IsEquipped), MethodType.Getter)]
    [HarmonyPostfix]
    private static void ToolCrest_IsEquipped_Postfix(ToolCrest __instance, ref bool __result)
    {
        if (ConfigLease.IsHeld && Gate.Crest)
        {
            __result = ReferenceEquals(__instance, ConfigLease.SpoofCrest);
        }
    }

    [HarmonyPatch(typeof(CheckIfCrestEquipped), nameof(CheckIfCrestEquipped.IsTrue), MethodType.Getter)]
    [HarmonyPrefix]
    private static bool CheckIfCrestEquipped_IsTrue_Prefix(CheckIfCrestEquipped __instance, ref bool __result)
    {
        if (__instance.Fsm?.Name == "Bind" && __instance.Fsm.ActiveStateName == "Can Bind?")
        {
            Bind.OnBindCheck(__instance.Fsm);
        }

        if (!ConfigLease.IsHeld || !Gate.Crest)
        {
            return true;
        }

        var crest = __instance.Crest != null ? __instance.Crest.Value as ToolCrest : null;
        __result = crest != null && ReferenceEquals(crest, ConfigLease.SpoofCrest);
        return false;
    }
}

/// <summary>Base and upgraded Seafarer share one ConfigGroup. Only expose the base identity.</summary>
internal static class Seafarer
{
#if INSTALLED_GAME
    internal static ToolCrest? Base => Gameplay.SeafarerV1Crest;
    internal static bool Fishing(HeroControllerStates cs) => cs.lineCasterActive;
    internal static bool Harpooning(HeroControllerStates cs) => cs.isHarpoonDashing;
#else
    // The public reference pack predates Sea of Sorrow. CI resolves DLC members at runtime.
    private static readonly System.Reflection.PropertyInfo? BaseCrest = AccessTools.Property(typeof(Gameplay), "SeafarerV1Crest");
    internal static ToolCrest? Base => BaseCrest?.GetValue(null) as ToolCrest;
    private static readonly System.Reflection.FieldInfo? Line = typeof(HeroControllerStates).GetField("lineCasterActive");
    private static readonly System.Reflection.FieldInfo? Harpoon = typeof(HeroControllerStates).GetField("isHarpoonDashing");
    internal static bool Fishing(HeroControllerStates cs) => Line?.GetValue(cs) is true;
    internal static bool Harpooning(HeroControllerStates cs) => Harpoon?.GetValue(cs) is true;
#endif

    internal static bool IsActive => ConfigLease.SpoofCrest != null && ReferenceEquals(ConfigLease.SpoofCrest, Base);

    internal static bool InFollowUp(HeroController hero)
    {
        if (!IsActive || !Gate.Crest) return false;
        var fsm = hero.crestAttacksFSM;
        return fsm != null && fsm.isActiveAndEnabled && Rules.IsSeafarerSequence(fsm.ActiveStateName);
    }

    internal static bool BlocksRoll(HeroController hero)
    {
        var cs = hero.cState;
        return cs == null || cs.dead || cs.transitioning || cs.hazardDeath || cs.hazardRespawning
            || cs.isInCutsceneMovement || ToolPool.IsFishing(hero) || Harpooning(cs) || InFollowUp(hero);
    }
}

/// <summary>The native Tear Type? action consumes pips without checking the equipped crest.
/// Even a pre-existing V2 charge must not upgrade a random V1 follow-up.</summary>
#if INSTALLED_GAME
[HarmonyPatch(typeof(HeroController), nameof(HeroController.SeafarerTearConsumePip))]
#else
[HarmonyPatch]
#endif
internal static class SeafarerTearPatch
{
#if !INSTALLED_GAME
#pragma warning disable HARMONIZE004 // The portable API predates this optional method.
    private static bool Prepare() => typeof(HeroController).GetMethod("SeafarerTearConsumePip") != null;

    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method(typeof(HeroController), "SeafarerTearConsumePip");

#pragma warning restore HARMONIZE004
#endif

    [HarmonyPrefix]
    private static bool Prefix(ref bool __result)
    {
        if (!Gate.Crest || !Seafarer.IsActive) return true;
        __result = false;
        return false;
    }
}
