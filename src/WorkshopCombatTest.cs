using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BackroomsWorkshop
{
    public sealed partial class Workshop
    {
        private const int MaxConfiguredDummyHealth = 1000000000;
        private string dummyHealthInput = "99999";
        private int queuedDummyHealth = 99999, trainingDummyHealth = 99999;
        private bool dummyRefill = true, queuedDummyRefill = true, trainingDummyRefill = true;
        private const int MaxTrainingTargets = 8;
        private const string TrainingIdPrefix = "workshop_training_dummy_";
        private int dummyCount = 1, queuedDummyCount, lastDummyRound;
        private object trainingServer;
        private bool startingTraining;
        private MethodInfo startTrainingCombat, finishDummyTurn, trainingLog;
        private Type trainingEnemyDef;

        private void BindCombatTest(Type server, Type player)
        {
            var enemy = Game.TypeOf("GameServer+Enemy");
            trainingEnemyDef = Game.TypeOf("EnemyDef");
            startTrainingCombat = Game.Method(server, "StartCombat", typeof(string[]),
                Game.TypeOf("Aftermath"), typeof(string), typeof(List<>).MakeGenericType(player));
            finishDummyTurn = Game.Method(server, "EndEnemyAction", enemy);
            trainingLog = Game.Method(server, "Log", typeof(string));
            Patch(startEvent, "BeforeTrainingEvent");
            Patch(Game.Method(enemy, "set_hp", typeof(int)), "ProtectTrainingDummy");
            Patch(Game.Method(server, "EnemyAct", enemy), "SkipTrainingEnemyAttack");
            Patch(Game.Method(server, "ExtraEnemies", typeof(int), typeof(int), typeof(int)), "NoTrainingReinforcements");
            Patch(Game.Method(server, "ClearCombat"), "ClearTrainingCombat");
            Patch(Game.Method(server, "MoreMods6666", enemy), "SkipTrainingFloorModifier");
            Patch(Game.Method(server, "Blacken6666", enemy), "SkipTrainingFloorModifier");
            harmony.Patch(Game.Method(server, "RollEnemyMods", typeof(int), trainingEnemyDef), postfix: Hook("ClearTrainingMods"));
            harmony.Patch(Game.Method(server, "LnyRoundStart"), postfix: Hook("RefillTrainingRound"));
            harmony.Patch(Game.Method(server, "FleeDC"), postfix: Hook("TrainingFleeDifficulty"));
        }

        private void DrawCombatTest()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("傷害數據測試", heading);
            GUILayout.Label("啟用後，下一個事件會改成一次木樁戰鬥。木樁不出手，最低保留 1 點體力。可設定血量與回復方式。逃離難度為 0。", label);
            GUILayout.BeginHorizontal();
            GUILayout.Label("木樁數量", label, GUILayout.Width(100));
            for (int count = 1; count <= MaxTrainingTargets; count++)
                if (Button(count.ToString(), 42, count == dummyCount)) dummyCount = count;
            GUILayout.EndHorizontal();
            dummyHealthInput = Field("木樁血量", dummyHealthInput, 0);
            dummyRefill = GUILayout.Toggle(dummyRefill, "每回合開始時回滿血量");
            if (!dummyRefill) GUILayout.Label("關閉回滿後，木樁保留受到的傷害，最低維持 1 點體力。", muted);
            GUILayout.BeginHorizontal();
            if (Button(queuedDummyCount > 0 ? "更新排程" : "啟用下一場木樁戰", 205, true))
                command = () =>
                {
                    RequirePlayer();
                    int health = ReadInt(dummyHealthInput, "木樁血量", 1, MaxConfiguredDummyHealth);
                    queuedDummyCount = dummyCount;
                    queuedDummyHealth = health;
                    queuedDummyRefill = dummyRefill;
                    Report("下一個事件將進入 " + queuedDummyCount + " 個木樁的戰鬥測試。");
                };
            if (queuedDummyCount > 0)
            {
                GUILayout.Label("已排定 " + queuedDummyCount + " 個木樁，血量 " + queuedDummyHealth + "，回滿 " + (queuedDummyRefill ? "開" : "關"), muted);
                if (Button("取消排程", 110)) command = () => { queuedDummyCount = 0; Report("已取消木樁戰排程。"); };
            }
            GUILayout.EndHorizontal();
            if (TrainingOn(runServer)) GUILayout.Label("木樁戰進行中。用戰鬥選單的「逃跑」離場。", muted);
            GUILayout.EndVertical();
        }

        private static bool BeforeTrainingEvent(object __instance, object __0)
        {
            var mod = active;
            if (mod == null || mod.startingTraining || mod.queuedDummyCount == 0 || __0 == null ||
                !ReferenceEquals(mod.runServer, __instance) || mod.Player() == null ||
                Game.Text(__instance, "phase") == "Combat") return true;
            int count = mod.queuedDummyCount;
            mod.queuedDummyCount = 0;
            try
            {
                mod.trainingDummyHealth = mod.queuedDummyHealth;
                mod.trainingDummyRefill = mod.queuedDummyRefill;
                mod.StartTraining(__instance, count);
                return !mod.TrainingOn(__instance);
            }
            catch (Exception error)
            {
                mod.ReportError("開啟木樁戰鬥", error);
                return Game.Text(__instance, "phase") != "Combat";
            }
        }

        private void StartTraining(object server, int count)
        {
            var defs = (IDictionary)Game.Read(Game.TypeOf("GameContent"), "enemies");
            var ids = new string[count];
            for (int i = 0; i < count; i++)
            {
                string suffix = (i + 1).ToString();
                string id = ids[i] = TrainingIdPrefix + suffix;
                var def = Activator.CreateInstance(trainingEnemyDef);
                Game.Write(def, "id", id);
                Game.Write(def, "name", count == 1 ? "測試木樁" : "測試木樁 " + suffix);
                Game.Write(def, "description", "用於觀察傷害與技能效果的木樁。");
                Game.Write(def, "hp", trainingDummyHealth);
                Game.Write(def, "armorClass", 10);
                Game.Write(def, "attackTexts", new[] { "維持不動。" });
                defs[id] = def;
            }
            trainingServer = server;
            startingTraining = true;
            lastDummyRound = -1;
            try
            {
                startTrainingCombat.Invoke(server, new object[] { ids, null, "傷害數據測試", null });
            }
            finally
            {
                startingTraining = false;
                if (Game.Text(server, "phase") != "Combat") trainingServer = null;
            }
            if (ReferenceEquals(trainingServer, server))
            {
                InitializeDummies(server, trainingDummyHealth);
                trainingLog.Invoke(server, new object[] { "【傷害數據測試】" + count + " 個木樁就位。逃離難度 0。" });
                Report("已進入木樁戰。");
            }
        }

        private bool TrainingOn(object server)
        {
            return server != null && ReferenceEquals(trainingServer, server) &&
                (startingTraining || Game.Text(server, "phase") == "Combat");
        }
        private static void ClearTrainingCombat(object __instance)
        {
            var mod = active;
            if (mod != null && !mod.startingTraining && ReferenceEquals(mod.trainingServer, __instance))
                mod.trainingServer = null;
        }
        private static bool TrainingDef(object definition)
        {
            return Game.Id(definition).StartsWith(TrainingIdPrefix, StringComparison.Ordinal);
        }
        private static bool TrainingDummy(object enemy) { return TrainingDef(Game.Read(enemy, "def")); }
        private static bool SkipTrainingFloorModifier(object __0) { return !TrainingDummy(__0); }
        private static void ClearTrainingMods(object __1, IList __result)
        {
            if (TrainingDef(__1) && __result != null) __result.Clear();
        }
        private static bool NoTrainingReinforcements(object __instance, ref int __result)
        {
            if (active == null || !active.startingTraining || !active.TrainingOn(__instance)) return true;
            __result = 0;
            return false;
        }
        private static void ProtectTrainingDummy(object __instance, ref int __0)
        {
            if (TrainingDummy(__instance)) __0 = Math.Max(1, Math.Min(Game.Number(__instance, "maxHp"), __0));
        }
        private static bool SkipTrainingEnemyAttack(object __instance, object __0, ref bool __result)
        {
            var mod = active;
            if (mod == null || !mod.TrainingOn(__instance) || !TrainingDummy(__0)) return true;
            mod.finishDummyTurn.Invoke(__instance, new[] { __0 });
            __result = false;
            return false;
        }
        private static void RefillTrainingRound(object __instance)
        {
            var mod = active;
            if (mod == null || !mod.TrainingOn(__instance) || !mod.trainingDummyRefill) return;
            int round = Game.Number(__instance, "round");
            if (round == mod.lastDummyRound) return;
            mod.lastDummyRound = round;
            FillDummies(__instance);
        }
        private static void InitializeDummies(object server, int health)
        {
            foreach (var enemy in Game.Each(Game.Read(server, "enemies")).Where(TrainingDummy))
            {
                Game.Write(enemy, "maxHp", health);
                Game.Write(enemy, "hp", health);
            }
        }
        private static void FillDummies(object server)
        {
            foreach (var enemy in Game.Each(Game.Read(server, "enemies")).Where(TrainingDummy))
            {
                int health = Game.Number(enemy, "maxHp");
                Game.Write(enemy, "hp", health);
            }
        }
        private static void TrainingFleeDifficulty(object __instance, ref int __result)
        {
            if (active != null && active.TrainingOn(__instance)) __result = 0;
        }
    }
}
