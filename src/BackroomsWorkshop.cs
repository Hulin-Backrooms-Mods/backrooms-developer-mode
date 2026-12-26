using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BackroomsWorkshop
{
    [BepInPlugin(PluginId, "開發者模式模組", "0.2.7")]
    public sealed partial class Workshop : BaseUnityPlugin
    {
        private const string PluginId = "local.hulin.workshop";
        private static Workshop active;
        private Harmony harmony;
        private UnityEngine.Object game;
        private object runServer, runPlayer;
        private MethodInfo startEvent, travel, newItem, addItem, syncStats, broadcast, getItem;
        private Catalog catalog;
        private bool invincible, forceCritical, inTransition, ready, opened;
        private Choice nextEvent, nextFloor;
        private bool replaceNextEncounter;
        private int floorAfter;
        private readonly Queue<Preset> workOrders = new Queue<Preset>();
        private readonly List<string> registered = new List<string>();
        private Action command;
        private string notice;
        private GameObject shield;
        private bool oldCursor;
        private CursorLockMode oldLock;

        private void Awake()
        {
            try
            {
                var server = Game.TypeOf("GameServer");
                var player = Game.TypeOf("GameServer+Player");
                var item = Game.TypeOf("ItemDef");
                var instance = Game.TypeOf("ItemInstance");
                startEvent = Game.Method(server, "StartEvent", Game.TypeOf("EventDef"), typeof(bool));
                travel = Game.Method(server, "Travel", typeof(string));
                newItem = Game.Method(server, "NewInstance", item);
                addItem = Game.Method(server, "AddToInventory", player, instance);
                syncStats = Game.Method(server, "SyncMaxStats", player);
                broadcast = Game.Method(Game.TypeOf("BackroomsGame"), "BroadcastState");
                getItem = Game.Method(Game.TypeOf("Items"), "Get", typeof(string));
                BindAdventureMethods(server, player);
                harmony = new Harmony(PluginId);
                Patch(Game.Method(player, "set_hp", typeof(int)), "KeepHp");
                Patch(Game.Method(player, "set_sanity", typeof(int)), "KeepSanity");
                Patch(Game.Method(server, "Change", player, typeof(int), typeof(int)), "KeepVitals");
                Patch(Game.Method(server, "BeginExplore"), "BeforeExplore");
                Patch(Game.Method(server, "ResolvePath"), "BeforePath");
                Patch(Game.Method(server, "StartGame"), "BeforeStartingAdventure");
                harmony.Patch(Game.Method(server, "get_CommissionFull"), postfix: Hook("AllowExplicitCommission"));
                Patch(Game.Method(server, "EnterLevel", typeof(string)), "BeforeEnterLevel");
                harmony.Patch(travel, prefix: Hook("BeforeTravel"), finalizer: Hook("FinishTravel"));
                BindCombatTest(server, player);
                BindCriticalRolls(server, player);
                active = this;
                ready = true;
                Logger.LogInfo("The Backrooms Workshop ready. Press F9.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchSelf();
                Logger.LogError(error);
            }
        }

        private void Patch(MethodInfo original, string prefix)
        {
            harmony.Patch(original, prefix: Hook(prefix));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(Workshop).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        private void Update()
        {
            if (!ready) return;
            if (game == null) game = FindFirstObjectByType(Game.TypeOf("BackroomsGame"));
            bool guest = game != null && Game.Guest(game);
            var keyboard = Keyboard.current;
            if (guest && keyboard != null && keyboard.f9Key.wasPressedThisFrame) SetOpen(!opened);
            if (!guest && opened) SetOpen(false);

            var server = guest ? Game.Read(game, "server") : null;
            if (startingRole != null && !ReferenceEquals(startingServer, server))
                startingRole = null;
            var player = Game.OwnPlayer(game, server);
            string phase = Game.Text(server, "phase");
            if (runServer != null && (!ReferenceEquals(runServer, server) ||
                (player != null && !ReferenceEquals(player, runPlayer)) || phase == "Lobby" || !guest))
                ClearRun();
            if (player != null && phase != "Lobby" && phase != "GameOver")
            {
                runServer = server;
                runPlayer = player;
                if (workOrders.Count > 0 && Time.unscaledTime >= nextGrantTime)
                {
                    nextGrantTime = Time.unscaledTime + 0.5f;
                    Try("交付自訂裝備", DeliverOrder);
                }
            }
            if (phase == "GameOver" || (runPlayer != null && player == null))
            {
                invincible = false;
                forceCritical = false;
                nextEvent = nextFloor = null;
                ClearAdventureQueues();
            }
            var pending = command;
            command = null;
            if (guest && pending != null) Try("執行操作", pending);
        }

        private float nextGrantTime;

        private object Player()
        {
            if (game == null || !ReferenceEquals(Game.Read(game, "server"), runServer)) return null;
            string phase = Game.Text(runServer, "phase");
            return phase == "GameOver" || phase == "Lobby" ? null : Game.OwnPlayer(game, runServer);
        }

        private object RequirePlayer()
        {
            var player = Player();
            if (player == null) throw new InvalidOperationException("請先進入隔離的單人冒險。");
            return player;
        }

        private static void KeepHp(object __instance, ref int __0)
        {
            if (Protected(__instance)) __0 = Math.Max(__0, Game.Number(__instance, "hp"));
        }

        private static void KeepSanity(object __instance, ref int __0)
        {
            if (Protected(__instance)) __0 = Math.Max(__0, Game.Number(__instance, "sanity"));
        }

        private static bool Protected(object player)
        {
            return active != null && active.invincible && ReferenceEquals(active.runPlayer, player) &&
                ReferenceEquals(active.Player(), player);
        }

        private static void KeepVitals(object __0, ref int __1, ref int __2)
        {
            if (!Protected(__0)) return;
            __1 = Math.Max(0, __1);
            __2 = Math.Max(0, __2);
        }

        private static bool BeforeExplore(object __instance)
        {
            return active == null || active.OnExplore(__instance);
        }

        private static bool BeforePath(object __instance)
        {
            var mod = active;
            if (mod == null || mod.inTransition || !mod.replaceNextEncounter || mod.nextEvent == null ||
                mod.nextFloor != null || !ReferenceEquals(mod.runServer, __instance) || mod.Player() == null ||
                Game.Text(__instance, "phase") != "Explore") return true;
            return !mod.TryQueuedEvent(__instance);
        }

        private bool OnExplore(object server)
        {
            if (inTransition || (nextFloor == null && nextEvent == null && questReturns.Count == 0) ||
                !ReferenceEquals(server, runServer) || Player() == null) return true;
            if (nextFloor != null && Game.Number(server, "nodesCleared") > floorAfter)
            {
                var floor = nextFloor;
                nextFloor = null;
                bool moved = false;
                inTransition = true;
                try
                {
                    var before = Game.Read(server, "level");
                    travel.Invoke(server, new object[] { floor.Id });
                    var after = Game.Read(server, "level");
                    moved = !ReferenceEquals(before, after) || Game.Id(after) == floor.Id;
                    Report(Game.Id(after) == floor.Id ? "抵達 " + floor.Label : "遊戲改寫了換樓結果，目前在 " + Game.Text(after, "title") + "。");
                }
                catch (Exception error) { ReportError("換樓", error); }
                finally { inTransition = false; }
                if (moved) return false;
            }
            if (TryReturnQuest(server)) return false;
            return !TryQueuedEvent(server);
        }

        private bool TryQueuedEvent(object server)
        {
            if (nextEvent == null) return false;
            var selected = nextEvent;
            nextEvent = null;
            replaceNextEncounter = false;
            inTransition = true;
            try
            {
                var previous = Game.Read(server, "currentEvent");
                string previousPhase = Game.Text(server, "phase");
                startEvent.Invoke(server, new[] { selected.Value, (object)false });
                var current = Game.Read(server, "currentEvent");
                string phase = Game.Text(server, "phase");
                if (Game.Id(current) == selected.Id ||
                    ((!ReferenceEquals(previous, current) || phase != previousPhase) &&
                    (phase == "Event" || phase == "Result" || phase == "Combat" || phase == "GameOver")))
                {
                    Report(Game.Id(current) == selected.Id ? "已載入事件 " + selected.Label :
                        "遊戲處理指定事件後進入 " + phase + "，目前事件 " + Game.Id(current) + "。");
                    return true;
                }
                Report("遊戲沒有開啟指定事件 " + selected.Label + "。");
            }
            catch (Exception error) { ReportError("指定事件", error); }
            finally { inTransition = false; }
            return false;
        }

        private void Try(string operation, Action action)
        {
            try { action(); }
            catch (Exception error) { ReportError(operation, error); }
        }

        private void ReportError(string operation, Exception error)
        {
            var cause = error.GetBaseException();
            notice = operation + "失敗 · " + cause.Message;
            if (!(cause is InvalidOperationException || cause is FormatException)) Logger.LogWarning(error);
        }

        private void Report(string message)
        {
            notice = message;
            Logger.LogInfo(message);
        }

        private void RefreshGame()
        {
            broadcast.Invoke(game, null);
        }

        private bool Give(object player, object definition, string affixes)
        {
            var instance = newItem.Invoke(runServer, new[] { definition });
            if (instance == null) return false;
            if (affixes != null)
            {
                Game.Write(instance, "affixes", affixes);
                Game.Write(instance, "affixAt", 0);
            }
            return (bool)addItem.Invoke(runServer, new[] { player, instance });
        }

        private IDictionary ItemsById()
        {
            getItem.Invoke(null, new object[] { "__workshop_init__" });
            return (IDictionary)Game.Read(Game.TypeOf("Items"), "byId");
        }

        private void DeliverOrder()
        {
            var player = RequirePlayer();
            var order = workOrders.Peek();
            var items = ItemsById();
            string id = Game.Id(order.Definition);
            items.Add(id, order.Definition);
            bool added = false;
            try { added = Give(player, order.Definition, order.Affixes); }
            finally { if (!added) items.Remove(id); }
            if (!added)
            {
                nextGrantTime = Time.unscaledTime + 3;
                notice = "背包暫時放不下自訂裝備。空出位置後會重試。";
                return;
            }
            workOrders.Dequeue();
            registered.Add(id);
            RefreshGame();
            Report("已交付 " + Game.Text(order.Definition, "name") + " 到背包。");
        }

        private void ClearRun()
        {
            if (registered.Count > 0)
            {
                var items = ItemsById();
                foreach (string id in registered) items.Remove(id);
                registered.Clear();
            }
            runServer = runPlayer = equippedTarget = null;
            invincible = false;
            forceCritical = false;
            nextFloor = nextEvent = null;
            ClearAdventureQueues();
            draftPlayer = null;
        }

        private void SetOpen(bool value)
        {
            if (opened == value) return;
            opened = value;
            if (!value)
            {
                if (shield != null) shield.SetActive(false);
                Cursor.lockState = oldLock;
                Cursor.visible = oldCursor;
                return;
            }
            oldLock = Cursor.lockState;
            oldCursor = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (shield == null)
            {
                shield = new GameObject("Workshop Pointer Shield", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                shield.transform.SetParent(transform, false);
                var canvas = shield.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32766;
                var surface = new GameObject("Surface", typeof(RectTransform), typeof(Image));
                surface.transform.SetParent(shield.transform, false);
                var rect = surface.GetComponent<RectTransform>();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                surface.GetComponent<Image>().color = Color.clear;
            }
            shield.SetActive(true);
            Try("讀取遊戲資料", () => RefreshCatalog(false));
        }

        private void OnDestroy()
        {
            SetOpen(false);
            if (active == this)
            {
                active = null;
                if (harmony != null) harmony.UnpatchSelf();
                ClearRun();
            }
            if (shield != null) Destroy(shield);
            if (font != null) Destroy(font);
            foreach (var texture in uiTextures) Destroy(texture);
        }

        private sealed class Preset
        {
            internal readonly object Definition;
            internal readonly string Affixes;
            internal Preset(object definition, string affixes) { Definition = definition; Affixes = affixes; }
        }
    }
}

