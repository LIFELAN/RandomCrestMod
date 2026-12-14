using System;
using System.Collections.Generic;
using RandomCrestMod.Core;

var failures = 0;
var checks = 0;

void Check(string name, bool ok)
{
    checks++;
    if (!ok)
    {
        failures++;
        Console.WriteLine("FAIL: " + name);
    }
}

void CheckEq<T>(string name, T expected, T actual)
{
    Check($"{name} (expected {expected}, got {actual})", Equals(expected, actual));
}

void CheckNear(string name, float expected, float actual)
{
    Check($"{name} (expected {expected}, got {actual})", Math.Abs(expected - actual) < 1e-5f);
}

// Tool budget: base 16, +25% per pouch level, rounded half up.
CheckEq("uses base", 16, Rules.UsesPerBench(16, 0));
CheckEq("uses pouch 1", 20, Rules.UsesPerBench(16, 1));
CheckEq("uses pouch 2", 24, Rules.UsesPerBench(16, 2));
CheckEq("uses pouch 3", 28, Rules.UsesPerBench(16, 3));
CheckEq("uses rounds half up", 3, Rules.UsesPerBench(2, 1));
CheckEq("uses never below 1", 1, Rules.UsesPerBench(0, 0));
CheckEq("uses negative pouch ignored", 16, Rules.UsesPerBench(16, -2));

// Extra throws need the statue; pouch level plus Quick Sling.
CheckEq("no statue no extra", 0, Rules.ExtraThrows(false, 3, true));
CheckEq("statue pouch 0", 0, Rules.ExtraThrows(true, 0, false));
CheckEq("statue pouch 2", 2, Rules.ExtraThrows(true, 2, false));
CheckEq("statue pouch 2 + quick sling", 3, Rules.ExtraThrows(true, 2, true));

// Free throw: 2% per collected red tool, +2% curvesickle, capped at 40%.
CheckNear("free throw none", 0f, Rules.FreeThrowChance(0, false));
CheckNear("free throw 5 tools", 0.10f, Rules.FreeThrowChance(5, false));
CheckNear("free throw curvesickle", 0.12f, Rules.FreeThrowChance(5, true));
CheckNear("free throw capped", 0.40f, Rules.FreeThrowChance(50, true));

// Spell refund: 3% per collected skill, max six skills.
CheckNear("spell refund 0", 0f, Rules.SpellRefundChance(0));
CheckNear("spell refund 6", 0.18f, Rules.SpellRefundChance(6));

// Silk discount keeps at least one silk.
CheckEq("silk 4 -> 3", 3, Rules.SilkSkillCost(4, 1));
CheckEq("silk 3 -> 2", 2, Rules.SilkSkillCost(3, 1));
CheckEq("silk floor 1", 1, Rules.SilkSkillCost(1, 5));

// Pouch shards and cursed rosaries.
CheckEq("pouch shards 2 levels", 1600, Rules.ShardsForPouchUpgrades(2));
CheckEq("pouch shards negative", 0, Rules.ShardsForPouchUpgrades(-1));
CheckEq("cursed 9 silk", 90, Rules.CursedRosaries(9));
CheckEq("cursed 0 silk", 0, Rules.CursedRosaries(0));

// Taunt weights: 80 / 14 / 6.
CheckEq("taunt 0.0 standard", TauntFlavour.Standard, Rules.RollTaunt(0.0f));
CheckEq("taunt 0.79 standard", TauntFlavour.Standard, Rules.RollTaunt(0.79f));
CheckEq("taunt 0.80 beast", TauntFlavour.Beast, Rules.RollTaunt(0.80f));
CheckEq("taunt 0.93 beast", TauntFlavour.Beast, Rules.RollTaunt(0.93f));
CheckEq("taunt 0.94 rings", TauntFlavour.Rings, Rules.RollTaunt(0.94f));
CheckEq("taunt 0.999 rings", TauntFlavour.Rings, Rules.RollTaunt(0.999f));

// Taunt payouts.
CheckEq("payout beast", 60, Rules.TauntRosaries(TauntFlavour.Beast, 0));
CheckEq("payout rings", 80, Rules.TauntRosaries(TauntFlavour.Rings, 0));
CheckEq("payout standard roll 30", 30, Rules.TauntRosaries(TauntFlavour.Standard, 30));
CheckEq("payout standard capped", 50, Rules.TauntRosaries(TauntFlavour.Standard, 99));
CheckEq("payout standard floor", 0, Rules.TauntRosaries(TauntFlavour.Standard, -5));

// Taunt offer needs completion and 80 shards.
Check("offer needs completion", !Rules.CanOfferTaunt(false, 500));
Check("offer needs shards", !Rules.CanOfferTaunt(true, 79));
Check("offer ok", Rules.CanOfferTaunt(true, 80));

// All entry paths, the two native second-input states, and the teardown.
foreach (var state in new[] { "SF Hook", "SF Hook Wall", "SF Hook Dash", "SF Downstab",
    "Hooked", "Drop", "Tear Antic", "Tear Type?", "Tear Regular", "Tear End", "Hook To Tool", "Drop To Dash" })
    Check("hold " + state, Rules.IsSeafarerSequence(state));
Check("release on idle", !Rules.IsSeafarerSequence("Idle"));
Check("release on reset", !Rules.IsSeafarerSequence(null));
Check("unrelated movement", !Rules.IsSeafarerSequence("Start Attack"));
Check("rod in initial pool", Rules.CanRollRed("Linecaster", false));
Check("rod never auto-thrown", !Rules.CanRollRed("Linecaster", true));
Check("regular barrage", Rules.CanRollRed("Lightning Rod", true));
Check("empty tool stays out", !Rules.CanRollRed(null, false));
Check("rod retains native equip and ammo", Rules.IsFishingTool("Linecaster") && !Rules.IsSharedTool("Linecaster"));
foreach (var state in new[] { "Caster Start", "Caster Charge Ground", "Caster Air Cancelable",
    "Set Lure Spawn", "Caster Fishing", "Caster Hook", "Caster Attack", "Reel In", "Linecaster End" })
    Check("keep rod during " + state, Rules.IsFishingSequence(false, state));
Check("native fishing flag", Rules.IsFishingSequence(true, null));
Check("release after fishing", !Rules.IsFishingSequence(false, "Idle"));
Check("release on interrupted fishing", !Rules.IsFishingSequence(false, null));
Check("unrelated tool", !Rules.IsFishingSequence(false, "Fisherpin"));
Check("extractor native equip only", !Rules.IsFishingTool("Extractor") && !Rules.IsSharedTool("Extractor"));
Check("normal red tool", Rules.IsSharedTool("Lightning Rod"));
Check("empty slot", !Rules.IsSharedTool(null));
CheckEq("new save full", 16, Rules.RemainingUses(0, 16));
CheckEq("empty stays empty", 0, Rules.RemainingUses(1, 16));
CheckEq("partly depleted", 9, Rules.RemainingUses(10, 16));
CheckEq("smaller capacity", 8, Rules.RemainingUses(10, 8));

// The menu may replace the whole table, replace just Tools, or clear one key.
var sheets = new Dictionary<string, Dictionary<string, string>>();
Check("language table unavailable", !CrestText.Restore(null, true));
Check("first load", CrestText.Restore(sheets, true));
var firstTools = sheets["Tools"];
CheckEq("name", "纷乱", firstTools["CREST_RANDOMCREST_NAME"]);
CheckEq("description", "你永远不知道下一秒会发生什么。", firstTools["CREST_RANDOMCREST_DESC"]);
Check("no repeat write", !CrestText.Restore(sheets, true));
sheets = new Dictionary<string, Dictionary<string, string>>();
Check("same language menu reload", CrestText.Restore(sheets, true));
Check("old table detached", !ReferenceEquals(firstTools, sheets["Tools"]));
sheets["Tools"] = new Dictionary<string, string> { ["OTHER_MOD"] = "keep" };
Check("only Tools reloaded", CrestText.Restore(sheets, true));
sheets["Tools"].Remove(CrestText.NameKey);
Check("missing name", CrestText.Restore(sheets, true));
sheets["Tools"].Remove(CrestText.DescKey);
Check("missing description", CrestText.Restore(sheets, true));
sheets["Tools"][CrestText.NameKey] = "";
Check("empty translation", CrestText.Restore(sheets, true));
Check("change to English", CrestText.Restore(sheets, false));
CheckEq("English name", "Chaos", sheets["Tools"][CrestText.NameKey]);
CheckEq("English desc", "You never know what will happen next.", sheets["Tools"][CrestText.DescKey]);
Check("return to Chinese", CrestText.Restore(sheets, true));
CheckEq("other keys untouched", "keep", sheets["Tools"]["OTHER_MOD"]);

Console.WriteLine($"{checks - failures}/{checks} checks passed.");
return failures == 0 ? 0 : 1;
