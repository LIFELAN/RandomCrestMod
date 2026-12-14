using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace RandomCrestMod;

/// <summary>Extend only the payout predicate. The game's following IsInReaperMode
/// check still applies. Neither nested hits nor exceptions can change CurrentCrestID.</summary>
[HarmonyPatch(typeof(HealthManager), "TakeDamage", new[] { typeof(HitInstance) })]
internal static class ReaperPayoutPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var id = AccessTools.Field(typeof(PlayerData), nameof(PlayerData.CurrentCrestID));
        var equals = AccessTools.Method(typeof(string), "op_Equality", new[] { typeof(string), typeof(string) });
        var include = AccessTools.Method(typeof(Gate), nameof(Gate.AllowReaperPayout));
        int step = 0, hits = 0;
        foreach (var op in instructions)
        {
            yield return op;
            if (step == 2 && op.Calls(equals))
            {
                hits++;
                yield return new CodeInstruction(OpCodes.Call, include);
            }
            step = op.LoadsField(id) ? 1 : step == 1 && op.opcode == OpCodes.Ldstr && Equals(op.operand, "Reaper") ? 2 : 0;
        }
        if (hits != 1) RandomCrestModPlugin.LogError($"[Reaper] unexpected payout check count: {hits}");
    }
}
