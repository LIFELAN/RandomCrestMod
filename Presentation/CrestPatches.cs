using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using TeamCherry.Localization;
using HarmonyLib;

namespace RandomCrestMod;

/// <summary>
/// Keeps the mod crest registered and unlocked across save loads. The crest lives in memory only,
/// so it has to be re-added and re-unlocked for whichever save is active.
/// </summary>
[HarmonyPatch]
internal static class CrestPatches
{
    [HarmonyPatch(typeof(GameManager), "SetLoadedGameData", new[] { typeof(SaveGameData), typeof(int) })]
    [HarmonyPostfix]
    private static void GameManager_SetLoadedGameData_Postfix()
    {
        CrestService.EnsureCreated();
        CrestService.EnsureUnlocked();

        // The HUD / Bind Orb is rebuilt for the new save, so re-acquire the frame overlay.
        HudFrameService.Reset();

        RandomCrestRunner.ResetActions(null);
    }

    /// <summary>Scene load / respawn: the HUD and crest roots can be rebuilt here too.</summary>
    [HarmonyPatch(typeof(HeroController), "SceneInit")]
    [HarmonyPostfix]
    private static void HeroController_SceneInit_Postfix(HeroController __instance)
    {
        HudFrameService.Reset();
        RandomCrestRunner.ResetActions(__instance);
    }

    /// <summary>
    /// The bench crest list is rebuilt from <c>ToolItemManager.GetAllCrests()</c> every time the
    /// pane opens. Make sure the mod crest is registered (the list asset can be reloaded between
    /// saves) and unlocked for the current save before that rebuild happens.
    /// </summary>
    [HarmonyPatch(typeof(InventoryToolCrestList), "Setup")]
    [HarmonyPrefix]
    private static void InventoryToolCrestList_Setup_Prefix()
    {
        CrestService.EnsureCreated();
        CrestService.EnsureUnlocked();
    }

    /// <summary>
    /// <c>PlayerData.CountGameCompletion</c> adds <c>GetUnlockedCrestsCount() - 1</c>, which
    /// includes the always-unlocked mod crest. Remove exactly that one point so the mod crest does
    /// not inflate the save completion percentage. (The ALL_CRESTS achievement is left alone -
    /// because the mod crest is always unlocked its numerator and denominator stay balanced.)
    /// </summary>
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.CountGameCompletion))]
    [HarmonyPostfix]
    private static void PlayerData_CountGameCompletion_Postfix(PlayerData __instance)
    {
        if (CrestService.CountsTowardCompletion)
        {
            __instance.completionPercentage -= 1f;
        }
    }
}

/// <summary>Restore our text after the sheets are filled and before the game refreshes the UI.</summary>
[HarmonyPatch]
internal static class LocalisationPatches
{
    // The game can reload the same language when returning to the menu. DoSwitch performs
    // both the rebuild and the notifications, so a SwitchLanguage postfix alone is too late.
    [HarmonyPatch(typeof(Language), "DoSwitch", new[] { typeof(LanguageCode) })]
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> BeforeAssetRefresh(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var index = code.FindIndex(op => op.opcode == OpCodes.Ldtoken && Equals(op.operand, typeof(LocalizedAsset)));
        if (index < 0 || code.FindLastIndex(op => op.opcode == OpCodes.Ldtoken
                && Equals(op.operand, typeof(LocalizedAsset))) != index)
        {
            RandomCrestModPlugin.LogError("[Localisation] Unexpected DoSwitch layout, using post-switch and inventory checks.");
            return code;
        }

        // Insert immediately after the type token. The void call leaves the token on
        // the evaluation stack, preserves branch targets and runs even with zero assets.
        code.Insert(index + 1, new CodeInstruction(OpCodes.Call,
            AccessTools.Method(typeof(CrestService), nameof(CrestService.RefreshLocalisation))));
        return code;
    }

    [HarmonyPatch(typeof(Language), nameof(Language.SwitchLanguage), new[] { typeof(LanguageCode) })]
    [HarmonyPostfix]
    private static void SwitchLanguage_Postfix() => CrestService.RefreshLocalisation();
}
