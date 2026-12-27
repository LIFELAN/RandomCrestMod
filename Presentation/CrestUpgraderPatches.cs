using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using HutongGames.PlayMaker.Actions;

namespace RandomCrestMod;

/// <summary>Exclude Chaos only while Eva counts upgrade points. Both game versions
/// skip hidden crests, but 1.1.33502 can already skip the Hunter clone before that
/// check. Subtracting its slots afterwards would then remove six real points.</summary>
[HarmonyPatch(typeof(CountCrestUnlockPoints), nameof(CountCrestUnlockPoints.OnEnter))]
internal static class CrestUpgraderPatches
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var hidden = AccessTools.PropertyGetter(typeof(ToolCrest), nameof(ToolCrest.IsHidden));
        var skip = AccessTools.Method(typeof(CrestService), nameof(CrestService.SkipForEva));
        var hits = 0;
        foreach (var op in instructions)
        {
            if (op.Calls(hidden))
            {
                // The static helper consumes the same crest and returns the same bool type.
                // Keep the instruction's labels and exception blocks intact.
                op.opcode = OpCodes.Call;
                op.operand = skip;
                hits++;
            }
            yield return op;
        }
        if (hits != 1) RandomCrestModPlugin.LogError($"[Eva] unexpected IsHidden check count: {hits}");
    }
}
