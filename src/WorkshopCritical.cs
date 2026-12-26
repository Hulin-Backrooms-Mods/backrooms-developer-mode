using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BackroomsWorkshop
{
    public sealed partial class Workshop
    {
        private void BindCriticalRolls(Type server, Type player)
        {
            harmony.Patch(Game.Method(server, "AttackRoll", player), postfix: Hook("ForceAttackRoll"));
            harmony.Patch(Game.Method(server, "CritRoll", player, typeof(int)), postfix: Hook("ForceCrit"));
            harmony.Patch(Game.Method(server, "DdCrit", player, typeof(int)), postfix: Hook("ForceCrit"));
            var check = Game.Method(server, "Check", player, Game.TypeOf("Attr"), typeof(int), typeof(int));
            var resultHook = typeof(Workshop).GetMethod("ForceCheckResult", BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(check.ReturnType);
            harmony.Patch(check, postfix: new HarmonyMethod(resultHook),
                transpiler: Hook("ForceCheckDie"));
        }

        private static bool ForcesCritical(object player)
        {
            return active != null && active.forceCritical && player != null &&
                ReferenceEquals(active.runPlayer, player) && ReferenceEquals(active.Player(), player);
        }

        private static void ForceAttackRoll(object __0, ref int __result)
        {
            if (ForcesCritical(__0)) __result = 20;
        }

        private static void ForceCrit(object __0, ref bool __result)
        {
            if (ForcesCritical(__0)) __result = true;
        }

        private static int CheckDie(Random rng, int min, int max, object player)
        {
            return ForcesCritical(player) ? 20 : rng.Next(min, max);
        }

        private static IEnumerable<CodeInstruction> ForceCheckDie(IEnumerable<CodeInstruction> instructions)
        {
            var next = typeof(Random).GetMethod("Next", new[] { typeof(int), typeof(int) });
            var replacement = typeof(Workshop).GetMethod("CheckDie", BindingFlags.Static | BindingFlags.NonPublic);
            var code = new List<CodeInstruction>(instructions);
            int matches = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var instruction = code[i];
                if (i >= 2 && instruction.Calls(next) && code[i - 2].opcode == OpCodes.Ldc_I4_1 &&
                    code[i - 1].opcode == OpCodes.Ldc_I4_S && Convert.ToInt32(code[i - 1].operand) == 21)
                {
                    var player = new CodeInstruction(OpCodes.Ldarg_1);
                    player.labels.AddRange(instruction.labels);
                    instruction.labels.Clear();
                    player.blocks.AddRange(instruction.blocks);
                    instruction.blocks.Clear();
                    yield return player;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    matches++;
                }
                yield return instruction;
            }
            if (matches == 0) throw new InvalidOperationException("找不到屬性檢定 d20 擲骰位置。");
        }

        private static void ForceCheckResult<T>(object __0, ref T __result)
        {
            if (!ForcesCritical(__0)) return;
            object result = __result;
            if (result == null || Game.Yes(result, "critical")) return;
            int oldRoll = Game.Number(result, "roll");
            Game.Write(result, "roll", 20);
            Game.Write(result, "total", Game.Number(result, "total") - oldRoll + 20);
            Game.Write(result, "critical", true);
            Game.Write(result, "success", true);
            Game.Write(result, "fumble", false);
            Game.Write(result, "text", Game.Text(result, "text") + "（開發者模式：大成功）");
            __result = (T)result;
        }
    }
}
