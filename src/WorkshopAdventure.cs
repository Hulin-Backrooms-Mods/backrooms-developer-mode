using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using HulinCodex;

namespace BackroomsWorkshop
{
    public sealed partial class Workshop
    {
        private sealed class CombatCondition
        {
            internal readonly string Name, Field, Companion;
            internal readonly object On, Off, CompanionOn, CompanionOff;

            internal CombatCondition(string name, string field, object on, object off,
                string companion = null, object companionOn = null, object companionOff = null)
            {
                Name = name;
                Field = field;
                On = on;
                Off = off;
                Companion = companion;
                CompanionOn = companionOn;
                CompanionOff = companionOff;
            }

            internal bool Enabled(object player) { return !Equals(Game.Read(player, Field), Off); }

            internal void Set(object player, bool enabled)
            {
                Game.Write(player, Field, enabled ? On : Off);
                if (Companion != null) Game.Write(player, Companion, enabled ? CompanionOn : CompanionOff);
            }
        }

        private static readonly CombatCondition[] combatConditions =
        {
            new CombatCondition("體力護盾", "hpShield", 10, 0),
            new CombatCondition("理智護盾", "sanityShield", 10, 0),
            new CombatCondition("防禦", "defending", true, false, "guardBonus", 0, 0),
            new CombatCondition("閃避", "dodging", true, false),
            new CombatCondition("隱蔽", "hidden", true, false),
            new CombatCondition("瞄準", "steadyAim", 2, 0, "steadyFresh", true, false),
            new CombatCondition("鼓舞", "inspired", 2, 0, "inspiredFresh", true, false),
            new CombatCondition("暈眩", "stunned", true, false, "stunText", "暈眩", null)
        };

        private readonly Queue<object> questReturns = new Queue<object>();
        private MethodInfo addTrait, removeTrait, getCharacter, getTrait, learn, questDone, stepCount, xpToNext;
        private int playerTab, depthBeforeTravel;
        private int? nextDepth;
        private bool trackingTravel, acceptingCommission, showQuestPicker;
        private string nextDepthText = "";
        private Choice characterChoice, startingRole, questChoice;
        private string catalogRole;
        private CharacterPackLookup packs;
        private object startingServer;

        private void BindAdventureMethods(Type server, Type player)
        {
            var content = Game.TypeOf("GameContent");
            var quest = Game.TypeOf("QuestDef");
            addTrait = Game.Method(server, "AddTrait", player, typeof(string));
            removeTrait = Game.Method(server, "RemoveTrait", player, typeof(string));
            getCharacter = Game.Method(content, "Character", typeof(string));
            getTrait = Game.Method(content, "Trait", typeof(string));
            learn = Game.Method(server, "Learn", typeof(string));
            questDone = Game.Method(server, "QuestDone", quest);
            stepCount = Game.Method(server, "StepCount", quest);
            xpToNext = Game.Method(content, "XpToNext", typeof(int));
            packs = new CharacterPackLookup(server.Assembly);
        }

        private void ClearAdventureQueues()
        {
            queuedDummyCount = 0;
            trainingServer = null;
            nextDepth = null;
            trackingTravel = false;
            replaceNextEncounter = false;
            questReturns.Clear();
        }

        private void RefreshCatalog(bool force)
        {
            var player = Player();
            string role = Game.Text(player, "character");
            if (!force && catalog != null && role == catalogRole) return;
            if (role.Length > 0 && packs.HasLocalPack(role) && !packs.Loaded(role))
            {
                if (packs.Read(role)) Logger.LogInfo("Loaded local role events for " + role + ".");
                else Logger.LogWarning("Could not load the local role events for " + role + ".");
            }
            catalog = new Catalog(role);
            catalogRole = role;
            target = null;
            questChoice = null;
        }

        private static void BeforeTravel(object __instance, out bool __state)
        {
            var mod = active;
            __state = mod != null && !mod.trackingTravel && mod.nextDepth.HasValue &&
                ReferenceEquals(mod.runServer, __instance) && mod.Player() != null;
            if (!__state) return;
            mod.depthBeforeTravel = Game.Number(__instance, "levelsVisited");
            mod.trackingTravel = true;
        }

        private static void FinishTravel(bool __state)
        {
            if (__state && active != null) active.trackingTravel = false;
        }

        private static void BeforeEnterLevel(object __instance)
        {
            var mod = active;
            if (mod == null || !mod.trackingTravel || !mod.nextDepth.HasValue ||
                !ReferenceEquals(mod.runServer, __instance) || mod.Player() == null ||
                Game.Number(__instance, "levelsVisited") == mod.depthBeforeTravel) return;
            int depth = mod.nextDepth.Value;
            Game.Write(__instance, "levelsVisited", depth);
            mod.nextDepth = null;
            mod.Report("這次轉移後的探索深度已設為第 " + depth + " 層。");
        }

        private void DrawDepth()
        {
            GUILayout.Label("目前探索深度　第 " + Game.Number(runServer, "levelsVisited") + " 層", muted);
            GUILayout.BeginHorizontal();
            nextDepthText = Field("下次樓層數", nextDepthText, 100);
            if (Button("設定下次深度", 145, true))
                command = () =>
                {
                    RequirePlayer();
                    nextDepth = ReadInt(nextDepthText, "下次樓層數", 1, 9999);
                    Report("已排程下次轉移後的探索深度：第 " + nextDepth.Value + " 層。");
                };
            if (nextDepth.HasValue)
            {
                GUILayout.Label("已排定第 " + nextDepth.Value + " 層", label);
                if (Button("取消", 94)) command = () => nextDepth = null;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private IEnumerable<string> PlayerConditions(object player)
        {
            return ((List<string>)Game.Read(player, "traits")).Where(id =>
                Game.Yes(getTrait.Invoke(null, new object[] { id }), "condition"));
        }

        private void DrawConditions(object player)
        {
            GUILayout.BeginVertical(card);
            GUILayout.BeginHorizontal();
            GUILayout.Label("目前增益與異常", heading);
            if (Button("清除全部可編輯狀態", 205))
                command = () =>
                {
                    var own = RequirePlayer();
                    foreach (string id in PlayerConditions(own).ToArray())
                        removeTrait.Invoke(runServer, new[] { own, (object)id });
                    foreach (var condition in combatConditions.Where(status => status.Enabled(own))) condition.Set(own, false);
                    syncStats.Invoke(runServer, new[] { own });
                    RefreshGame();
                    Report("已清除可編輯的增益、異常與戰鬥狀態。");
                };
            GUILayout.EndHorizontal();
            var current = new HashSet<string>(PlayerConditions(player));
            foreach (string id in current)
            {
                var definition = getTrait.Invoke(null, new object[] { id });
                DrawConditionRow(Game.Text(definition, "name"), "移除", () => ChangeCondition(id, false));
            }
            if (current.Count == 0) GUILayout.Label("目前沒有可移除的持續狀態。", muted);
            GUILayout.EndVertical();
            GUILayout.BeginVertical(card);
            GUILayout.Label("戰鬥狀態", heading);
            GUILayout.Label("防禦、暈眩和護盾等狀態會依原本的戰鬥規則消耗或重置。", muted);
            foreach (var condition in combatConditions)
            {
                bool enabled = condition.Enabled(player);
                DrawConditionRow(condition.Name, enabled ? "移除" : "新增", () =>
                {
                    condition.Set(RequirePlayer(), !enabled);
                    RefreshGame();
                    Report((enabled ? "已移除" : "已新增") + condition.Name + "。");
                });
            }
            GUILayout.EndVertical();
            Pick("新增持續狀態名稱或 ID", catalog.Conditions, row => current.Contains(row.Id),
                row => command = () => ChangeCondition(row.Id, !current.Contains(row.Id)));
        }

        private void DrawConditionRow(string name, string action, Action callback)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(name, label);
            if (Button(action, 94)) command = callback;
            GUILayout.EndHorizontal();
        }

        private void ChangeCondition(string id, bool add)
        {
            var player = RequirePlayer();
            var method = add ? addTrait : removeTrait;
            string result = (string)method.Invoke(runServer, new[] { player, (object)id });
            syncStats.Invoke(runServer, new[] { player });
            RefreshGame();
            bool present = PlayerConditions(player).Contains(id);
            Report(present == add ? (add ? "已新增狀態 " : "已移除狀態 ") + id + "。" :
                string.IsNullOrEmpty(result) ? "遊戲沒有套用這個狀態變更。" : result);
        }

        private void DrawCharacters(object player)
        {
            string currentId = Game.Text(player, "character");
            var current = catalog.Characters.FirstOrDefault(row => row.Id == currentId);
            GUILayout.BeginVertical(card);
            GUILayout.Label("目前角色　" + (current == null ? "自訂角色" : current.Label), heading);
            GUILayout.Label("套用所選角色的基礎屬性與專屬特質。保留背包、裝備和這局的進度。", muted);
            if (characterChoice != null)
            {
                GUILayout.Label(characterChoice.Label + "　" + Game.Text(characterChoice.Value, "title"), label);
                if (characterChoice.Id != currentId && Button("立即切換角色", 172, true))
                {
                    var selected = characterChoice;
                    command = () => SwitchCharacter(selected);
                }
            }
            GUILayout.EndVertical();
            Pick("角色名稱或 ID", catalog.Characters, row => ReferenceEquals(row, characterChoice), row => characterChoice = row);
        }

        private void SwitchCharacter(Choice selected)
        {
            var own = RequirePlayer();
            SetRole(own, selected, true);
            syncStats.Invoke(runServer, new[] { own });
            ReadPlayerDraft(own);
            RefreshGame();
            Try("讀取角色事件", () => RefreshCatalog(false));
            Report("已切換角色為 " + selected.Label + "。");
        }

        private void SetRole(object own, Choice selected, bool preserveTraits)
        {
            var baseStats = Game.Read(selected.Value, "attributes") as int[];
            var existingStats = Game.Read(own, "attributes") as int[];
            if (baseStats == null || existingStats == null || baseStats.Length != existingStats.Length)
                throw new InvalidOperationException("這名角色沒有可套用的完整屬性。");
            string oldId = Game.Text(own, "character");
            var oldRole = string.IsNullOrEmpty(oldId) ? null : getCharacter.Invoke(null, new object[] { oldId });
            var oldInnate = Game.Each(Game.Read(oldRole, "traits")).OfType<string>();
            var current = (List<string>)Game.Read(own, "traits");
            var inherited = Game.Each(Game.Read(selected.Value, "traits")).OfType<string>();
            var updated = preserveTraits ? current.Except(oldInnate).Concat(inherited).Distinct().ToList() :
                inherited.Distinct().ToList();
            Game.Write(own, "character", selected.Id);
            Game.Write(own, "traits", updated);
            Game.Write(own, "attributes", (int[])baseStats.Clone());
            Game.Write(own, "sheetAttributes", (int[])baseStats.Clone());
        }

        private object LobbyPlayer()
        {
            if (game == null) return null;
            var host = Game.Read(game, "server");
            return Game.Text(host, "phase") == "Lobby" ? Game.LocalHostPlayer(game, host) : null;
        }

        private void DrawStartingCharacters()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("開局角色", heading);
            GUILayout.Label("可選擇遊戲資料中的全部角色。關閉 F9，照常按準備和開始冒險，就會套用選定的角色。", muted);
            if (Button("一鍵解鎖所有角色", 205, true)) command = UnlockLobbyCharacters;
            if (startingRole != null)
            {
                GUILayout.Label("已選　" + startingRole.Label, label);
                if (Button("取消開局角色", 155)) command = () => { startingRole = null; startingServer = null; };
            }
            if (characterChoice != null && Button("以「" + characterChoice.Name + "」開局", 235, true))
            {
                var selected = characterChoice;
                command = () =>
                {
                    if (LobbyPlayer() == null) throw new InvalidOperationException("請在單人建立角色畫面選擇。");
                    startingServer = Game.Read(game, "server");
                    startingRole = selected;
                    Report("已選定開局角色 " + selected.Label + "。");
                };
            }
            GUILayout.EndVertical();
            Pick("角色名稱或 ID", catalog.Characters, row => ReferenceEquals(row, characterChoice), row => characterChoice = row);
        }

        private void UnlockLobbyCharacters()
        {
            if (LobbyPlayer() == null || Game.Yes(game, "CloudOn"))
                throw new InvalidOperationException("請在離線單人大廳使用角色解鎖。");

            var profile = Game.Read(game, "profile");
            var unlocked = Game.Read(profile, "unlockedCharacters") as ICollection<string>;
            if (unlocked == null || unlocked.IsReadOnly)
                throw new InvalidOperationException("此版本的本機角色清單無法寫入。");

            var content = Game.TypeOf("GameContent");
            var hiddenHere = Game.Method(content, "HiddenHere", typeof(string));
            var hasCharacter = Game.Method(profile.GetType(), "HasCharacter", typeof(string));
            var lockedIds = catalog.Characters.Select(row => row.Id)
                .Where(id => !string.IsNullOrEmpty(id) &&
                    !(bool)hiddenHere.Invoke(null, new object[] { id }) &&
                    !(bool)hasCharacter.Invoke(profile, new object[] { id }))
                .Distinct(StringComparer.Ordinal).ToArray();
            foreach (string id in lockedIds) unlocked.Add(id);

            Report(lockedIds.Length == 0
                ? "原版選角可顯示的角色皆已解鎖。"
                : "已解鎖 " + lockedIds.Length + " 名角色。關閉 F9 後即可在原版介面選角。");
        }

        private static void BeforeStartingAdventure(object __instance)
        {
            var mod = active;
            if (mod == null || mod.startingRole == null || !ReferenceEquals(mod.startingServer, __instance)) return;
            var player = mod.LobbyPlayer();
            if (player == null) return;
            var role = mod.startingRole;
            mod.Try("套用開局角色", () =>
            {
                mod.SetRole(player, role, false);
                mod.startingRole = null;
                mod.startingServer = null;
                mod.Report("冒險以 " + role.Label + " 開始。");
            });
        }

        private void DrawQuests()
        {
            GUILayout.BeginVertical(card);
            GUILayout.BeginHorizontal();
            GUILayout.Label("已接委託", heading);
            if (Button(showQuestPicker ? "收起接取清單" : "開始接取任務", 184, showQuestPicker))
                showQuestPicker = !showQuestPicker;
            GUILayout.EndHorizontal();
            var quests = Game.Each(Game.Read(runServer, "OpenQuests")).ToArray();
            if (quests.Length == 0) GUILayout.Label("這局目前沒有尚未結案的委託。", muted);
            foreach (var quest in quests)
            {
                bool done = IsQuestDone(quest);
                bool queued = questReturns.Contains(quest);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Game.Text(quest, "title") + "　" + Game.Text(quest, "giver"), label);
                if (queued) GUILayout.Label("已排定交付劇情", muted, GUILayout.Width(170));
                else if (Button(done ? "開啟交付" : "立即完成", 156, true)) command = () => CompleteQuest(quest);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            if (!showQuestPicker) return;
            var known = Game.Read(runServer, "knowledge") as HashSet<string>;
            var available = catalog.Quests.Where(quest => known != null &&
                !known.Contains("quest:" + quest.Id) && !known.Contains("quest:" + quest.Id + ":closed")).ToArray();
            if (questChoice != null && available.Contains(questChoice))
            {
                GUILayout.BeginVertical(card);
                GUILayout.Label(questChoice.Label, heading);
                GUILayout.Label(Game.Text(questChoice.Value, "goal"), muted);
                if (Button("接取這項任務", 175, true))
                {
                    var selected = questChoice;
                    command = () => AcceptQuest(selected);
                }
                GUILayout.EndVertical();
            }
            Pick("任務名稱、角色或 ID", available, row => ReferenceEquals(questChoice, row), row => questChoice = row);
        }

        private static void AllowExplicitCommission(object __instance, ref bool __result)
        {
            var mod = active;
            if (mod != null && mod.acceptingCommission && ReferenceEquals(mod.runServer, __instance))
                __result = false;
        }

        private void AcceptQuest(Choice selected)
        {
            RequirePlayer();
            var known = Game.Read(runServer, "knowledge") as HashSet<string>;
            string key = "quest:" + selected.Id;
            if (known == null || known.Contains(key) || known.Contains(key + ":closed"))
                throw new InvalidOperationException("這個任務已接下或結案。");
            acceptingCommission = true;
            try { learn.Invoke(runServer, new object[] { key }); }
            finally { acceptingCommission = false; }
            if (!Game.Each(Game.Read(runServer, "OpenQuests")).Any(quest => Game.Id(quest) == selected.Id))
                throw new InvalidOperationException("遊戲尚未將它加入已接任務。");
            questChoice = null;
            RefreshGame();
            Report("已接取「" + selected.Name + "」。");
        }

        private bool IsQuestDone(object quest)
        {
            return (bool)questDone.Invoke(runServer, new[] { quest });
        }

        private void CompleteQuest(object quest)
        {
            RequirePlayer();
            if (!Game.Each(Game.Read(runServer, "OpenQuests")).Contains(quest))
                throw new InvalidOperationException("這個任務已結案或尚未接下。");
            string key = "quest:" + Game.Id(quest);
            if (!IsQuestDone(quest))
            {
                int count = (int)stepCount.Invoke(stepCount.IsStatic ? null : runServer, new[] { quest });
                for (int i = 1; i <= count && !IsQuestDone(quest); i++)
                    learn.Invoke(runServer, new object[] { key + ":" + i });
                if (!IsQuestDone(quest)) learn.Invoke(runServer, new object[] { key + ":done" });
                if (!IsQuestDone(quest)) throw new InvalidOperationException("遊戲沒有接受任務完成標記。");
            }
            if (Game.Read(quest, "turnIn") != null)
            {
                if (!questReturns.Contains(quest)) questReturns.Enqueue(quest);
                Report("已完成「" + Game.Text(quest, "title") + "」的目標。交付劇情會在探索交界開始。");
                if (Game.Text(runServer, "phase") == "Explore") TryReturnQuest(runServer);
            }
            else Report("已完成「" + Game.Text(quest, "title") + "」。");
            RefreshGame();
        }

        private bool TryReturnQuest(object server)
        {
            while (questReturns.Count > 0)
            {
                var quest = questReturns.Dequeue();
                if (!Game.Each(Game.Read(server, "OpenQuests")).Contains(quest) || !IsQuestDone(quest)) continue;
                var encounter = Game.Read(quest, "turnIn");
                if (encounter == null) continue;
                inTransition = true;
                try
                {
                    startEvent.Invoke(server, new[] { encounter, (object)false });
                    if (!ReferenceEquals(Game.Read(server, "currentEvent"), encounter))
                    {
                        Report("目標已完成，遊戲未開啟「" + Game.Text(quest, "title") + "」的交付劇情。");
                        continue;
                    }
                    learn.Invoke(server, new object[] { "quest:" + Game.Id(quest) + ":closed" });
                    Report("已開啟「" + Game.Text(quest, "title") + "」的交付劇情。");
                    return true;
                }
                catch (Exception error) { ReportError("開啟任務交付", error); }
                finally { inTransition = false; }
            }
            return false;
        }
    }
}
