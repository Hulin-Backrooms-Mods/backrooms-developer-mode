using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using HarmonyLib;
using HulinCodex;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BackroomsWorkshop;

[BepInPlugin("local.hulin.workshop", "開發者模式模組", "0.2.9")]
public sealed class Workshop : BaseUnityPlugin
{
	private sealed class Preset
	{
		internal readonly object Definition;

		internal readonly string Affixes;

		internal Preset(object definition, string affixes)
		{
			Definition = definition;
			Affixes = affixes;
		}
	}

	private sealed class CombatCondition
	{
		internal readonly string Name;

		internal readonly string Field;

		internal readonly string Companion;

		internal readonly object On;

		internal readonly object Off;

		internal readonly object CompanionOn;

		internal readonly object CompanionOff;

		internal CombatCondition(string name, string field, object on, object off, string companion = null, object companionOn = null, object companionOff = null)
		{
			Name = name;
			Field = field;
			On = on;
			Off = off;
			Companion = companion;
			CompanionOn = companionOn;
			CompanionOff = companionOff;
		}

		internal bool Enabled(object player)
		{
			return !object.Equals(Game.Read(player, Field), Off);
		}

		internal void Set(object player, bool enabled)
		{
			Game.Write(player, Field, enabled ? On : Off);
			if (Companion != null)
			{
				Game.Write(player, Companion, enabled ? CompanionOn : CompanionOff);
			}
		}
	}

	private const string PluginId = "local.hulin.workshop";

	private const int MaxConfiguredDummyHealth = 1000000000;

	private const int MaxTrainingTargets = 8;

	private const string TrainingIdPrefix = "workshop_training_dummy_";

	private static Workshop active;

	private Harmony harmony;

	private UnityEngine.Object game;

	private object runServer;

	private object runPlayer;

	private MethodInfo startEvent;

	private MethodInfo travel;

	private MethodInfo newItem;

	private MethodInfo addItem;

	private MethodInfo syncStats;

	private MethodInfo broadcast;

	private MethodInfo getItem;

	private Catalog catalog;

	private bool invincible;

	private bool forceCritical;

	private bool inTransition;

	private bool ready;

	private bool opened;

	private Choice nextEvent;

	private Choice nextFloor;

	private bool replaceNextEncounter;

	private int floorAfter;

	private readonly Queue<Preset> workOrders = new Queue<Preset>();

	private readonly List<string> registered = new List<string>();

	private Action command;

	private string notice;

	private GameObject shield;

	private bool oldCursor;

	private CursorLockMode oldLock;

	private float nextGrantTime;

	private static readonly CombatCondition[] combatConditions = new CombatCondition[8]
	{
		new CombatCondition("體力護盾", "hpShield", 10, 0),
		new CombatCondition("理智護盾", "sanityShield", 10, 0),
		new CombatCondition("防禦", "defending", true, false, "guardBonus", 0, 0),
		new CombatCondition("閃避", "dodging", true, false),
		new CombatCondition("隱蔽", "hidden", true, false),
		new CombatCondition("瞄準", "steadyAim", 2, 0, "steadyFresh", true, false),
		new CombatCondition("鼓舞", "inspired", 2, 0, "inspiredFresh", true, false),
		new CombatCondition("暈眩", "stunned", true, false, "stunText", "暈眩")
	};

	private readonly Queue<object> questReturns = new Queue<object>();

	private MethodInfo addTrait;

	private MethodInfo removeTrait;

	private MethodInfo getCharacter;

	private MethodInfo getTrait;

	private MethodInfo learn;

	private MethodInfo questDone;

	private MethodInfo stepCount;

	private MethodInfo xpToNext;

	private int playerTab;

	private int depthBeforeTravel;

	private int? nextDepth;

	private bool trackingTravel;

	private bool acceptingCommission;

	private bool showQuestPicker;

	private string nextDepthText = "";

	private Choice characterChoice;

	private Choice startingRole;

	private Choice questChoice;

	private string catalogRole;

	private CharacterPackLookup packs;

	private object startingServer;

	private static readonly string[] benchTabs = new string[4] { "物品底材", "數值與效果", "技能", "詞條" };

	private static readonly string[] commonFields = new string[22]
	{
		"slot", "damage", "damageTwoHanded", "damageType", "weaponType", "handedness", "attackAttr", "accuracy", "durability", "armor",
		"initiative", "maxHp", "maxSanity", "capacity", "sanityGuard", "heal", "calm", "food", "water", "magazine",
		"ammo", "addTrait"
	};

	private static readonly string[] commonLabels = new string[22]
	{
		"裝備部位", "傷害骰", "雙手傷害骰", "傷害類型", "武器類型", "握持方式", "攻擊屬性", "命中加成", "耐久", "護甲",
		"先攻", "生命上限", "理智上限", "背包容量", "理智減傷", "回血", "恢復理智", "飽食", "飲水", "彈匣容量",
		"彈藥 ID", "附加特質 ID"
	};

	private string fieldFilter = "";

	private bool launchingTraining;

	private string dummyArmorInput = "10";

	private int trainingDummyArmor = 10;

	private string dummyHealthInput = "99999";

	private int queuedDummyHealth = 99999;

	private int trainingDummyHealth = 99999;

	private int queuedDummyArmor = 10;

	private bool dummyRefill = true;

	private bool queuedDummyRefill = true;

	private bool trainingDummyRefill = true;

	private int dummyCount = 1;

	private int queuedDummyCount;

	private int lastDummyRound;

	private object trainingServer;

	private bool startingTraining;

	private MethodInfo startTrainingCombat;

	private MethodInfo finishDummyTurn;

	private MethodInfo trainingLog;

	private Type trainingEnemyDef;

	private static readonly string[] tabs = new string[7] { "角色狀態", "物品生成", "武器詞條", "事件與樓層", "裝備工作檯", "任務", "戰鬥測試" };

	private static readonly string[] attributes = new string[6] { "力量", "敏捷", "體質", "感知", "智力", "魅力" };

	private static readonly string[] playerFields = new string[7] { "hp", "sanity", "coins", "hunger", "thirst", "inventoryBase", "level" };

	private static readonly string[] playerLabels = new string[7] { "生命", "理智", "金錢", "飢餓", "口渴", "背包基礎容量", "角色等級" };

	private readonly Dictionary<string, string> query = new Dictionary<string, string>();

	private readonly Dictionary<string, int> pages = new Dictionary<string, int>();

	private readonly List<Texture2D> uiTextures = new List<Texture2D>();

	private readonly HashSet<string> buildSkills = new HashSet<string>();

	private readonly HashSet<string> buildAffixes = new HashSet<string>();

	private readonly Dictionary<string, string> buildFields = new Dictionary<string, string>();

	private Font font;

	private GUIStyle shell;

	private GUIStyle card;

	private GUIStyle button;

	private GUIStyle primary;

	private GUIStyle label;

	private GUIStyle muted;

	private GUIStyle title;

	private GUIStyle heading;

	private GUIStyle input;

	private int tab;

	private int travelTab;

	private int benchTab;

	private Vector2 scroll;

	private object draftPlayer;

	private object equippedTarget;

	private string[] playerDraft;

	private Choice spawn;

	private Choice selectedAffix;

	private Choice target;

	private Choice template;

	private string quantity = "1";

	private string depth = "0";

	private string buildName = "";

	private string buildDescription = "";

	private string[] gearAttributes = new string[6];

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
	private static extern bool GetUserNameW(StringBuilder name, ref uint size);

	private static bool IsTestAccount()
	{
		StringBuilder stringBuilder = new StringBuilder(256);
		uint size = (uint)stringBuilder.Capacity;
		if (GetUserNameW(stringBuilder, ref size))
		{
			return string.Equals(stringBuilder.ToString(), "HulinLanTest", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private void Awake()
	{
		string fileName = Path.GetFileName(Path.GetDirectoryName(Application.dataPath));
		if (!IsTestAccount() || !string.Equals(fileName, "Hulin-Radmin-Test", StringComparison.OrdinalIgnoreCase) || !Environment.GetCommandLineArgs().Contains("-guest"))
		{
			base.Logger.LogInfo("Workshop disabled outside the isolated -guest test copy.");
			return;
		}
		try
		{
			Type type = Game.TypeOf("GameServer");
			Type type2 = Game.TypeOf("GameServer+Player");
			Type type3 = Game.TypeOf("ItemDef");
			Type type4 = Game.TypeOf("ItemInstance");
			startEvent = Game.Method(type, "StartEvent", Game.TypeOf("EventDef"), typeof(bool));
			travel = Game.Method(type, "Travel", typeof(string));
			newItem = Game.Method(type, "NewInstance", type3);
			addItem = Game.Method(type, "AddToInventory", type2, type4);
			syncStats = Game.Method(type, "SyncMaxStats", type2);
			broadcast = Game.Method(Game.TypeOf("BackroomsGame"), "BroadcastState");
			getItem = Game.Method(Game.TypeOf("Items"), "Get", typeof(string));
			BindAdventureMethods(type, type2);
			harmony = new Harmony("local.hulin.workshop");
			harmony.Patch(Game.Method(Game.TypeOf("GameUI"), "BuildMenu", typeof(Transform)), null, Hook("TrainingMenuBuilt"));
			Patch(Game.Method(type2, "set_hp", typeof(int)), "KeepHp");
			Patch(Game.Method(type2, "set_sanity", typeof(int)), "KeepSanity");
			Patch(Game.Method(type, "Change", type2, typeof(int), typeof(int)), "KeepVitals");
			Patch(Game.Method(type, "BeginExplore"), "BeforeExplore");
			Patch(Game.Method(type, "ResolvePath"), "BeforePath");
			Patch(Game.Method(type, "StartGame"), "BeforeStartingAdventure");
			harmony.Patch(Game.Method(type, "get_CommissionFull"), null, Hook("AllowExplicitCommission"));
			Patch(Game.Method(type, "EnterLevel", typeof(string)), "BeforeEnterLevel");
			harmony.Patch(travel, Hook("BeforeTravel"), null, null, Hook("FinishTravel"), null);
			BindCombatTest(type, type2);
			BindCriticalRolls(type, type2);
			active = this;
			ready = true;
			base.Logger.LogInfo("The Backrooms Workshop ready. Press F9.");
		}
		catch (Exception data)
		{
			if (harmony != null)
			{
				harmony.UnpatchSelf();
			}
			base.Logger.LogError(data);
		}
	}

	private void Patch(MethodInfo original, string prefix)
	{
		harmony.Patch(original, Hook(prefix));
	}

	private static HarmonyMethod Hook(string name)
	{
		return new HarmonyMethod(typeof(Workshop).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
	}

	private void Update()
	{
		if (!ready)
		{
			return;
		}
		if (game == null)
		{
			game = UnityEngine.Object.FindFirstObjectByType(Game.TypeOf("BackroomsGame"));
		}
		bool flag = game != null && Game.Guest(game);
		Keyboard current = Keyboard.current;
		if (flag && current != null && current.f9Key.wasPressedThisFrame)
		{
			SetOpen(!opened);
		}
		if (!flag && opened)
		{
			SetOpen(value: false);
		}
		object obj = (flag ? Game.Read(game, "server") : null);
		if (startingRole != null && !object.ReferenceEquals(startingServer, obj))
		{
			startingRole = null;
		}
		object obj2 = Game.OwnPlayer(game, obj);
		string text = Game.Text(obj, "phase");
		if (runServer != null && (!object.ReferenceEquals(runServer, obj) || (obj2 != null && !object.ReferenceEquals(obj2, runPlayer)) || text == "Lobby" || !flag))
		{
			ClearRun();
		}
		if (obj2 != null && text != "Lobby" && text != "GameOver")
		{
			runServer = obj;
			runPlayer = obj2;
			if (workOrders.Count > 0 && Time.unscaledTime >= nextGrantTime)
			{
				nextGrantTime = Time.unscaledTime + 0.5f;
				Try("交付自訂裝備", DeliverOrder);
			}
		}
		if (text == "GameOver" || (runPlayer != null && obj2 == null))
		{
			invincible = false;
			forceCritical = false;
			nextEvent = (nextFloor = null);
			ClearAdventureQueues();
		}
		Action action = command;
		command = null;
		if (flag && action != null)
		{
			Try("執行操作", action);
		}
	}

	private object Player()
	{
		if (game == null || !object.ReferenceEquals(Game.Read(game, "server"), runServer))
		{
			return null;
		}
		string text = Game.Text(runServer, "phase");
		if (!(text == "GameOver") && !(text == "Lobby"))
		{
			return Game.OwnPlayer(game, runServer);
		}
		return null;
	}

	private object RequirePlayer()
	{
		object obj = Player();
		if (obj == null)
		{
			throw new InvalidOperationException("請先進入隔離的單人冒險。");
		}
		return obj;
	}

	private static void KeepHp(object __instance, ref int __0)
	{
		if (Protected(__instance))
		{
			__0 = Math.Max(__0, Game.Number(__instance, "hp"));
		}
	}

	private static void KeepSanity(object __instance, ref int __0)
	{
		if (Protected(__instance))
		{
			__0 = Math.Max(__0, Game.Number(__instance, "sanity"));
		}
	}

	private static bool Protected(object player)
	{
		if (active != null && active.invincible && object.ReferenceEquals(active.runPlayer, player))
		{
			return object.ReferenceEquals(active.Player(), player);
		}
		return false;
	}

	private static void KeepVitals(object __0, ref int __1, ref int __2)
	{
		if (Protected(__0))
		{
			__1 = Math.Max(0, __1);
			__2 = Math.Max(0, __2);
		}
	}

	private static bool BeforeExplore(object __instance)
	{
		if (!(active == null))
		{
			return active.OnExplore(__instance);
		}
		return true;
	}

	private static bool BeforePath(object __instance)
	{
		Workshop workshop = active;
		if (workshop == null || workshop.inTransition || !workshop.replaceNextEncounter || workshop.nextEvent == null || workshop.nextFloor != null || !object.ReferenceEquals(workshop.runServer, __instance) || workshop.Player() == null || Game.Text(__instance, "phase") != "Explore")
		{
			return true;
		}
		return !workshop.TryQueuedEvent(__instance);
	}

	private bool OnExplore(object server)
	{
		if (inTransition || (nextFloor == null && nextEvent == null && questReturns.Count == 0) || !object.ReferenceEquals(server, runServer) || Player() == null)
		{
			return true;
		}
		if (nextFloor != null && Game.Number(server, "nodesCleared") > floorAfter)
		{
			Choice choice = nextFloor;
			nextFloor = null;
			bool flag = false;
			inTransition = true;
			try
			{
				object objA = Game.Read(server, "level");
				travel.Invoke(server, new object[1] { choice.Id });
				object obj = Game.Read(server, "level");
				flag = !object.ReferenceEquals(objA, obj) || Game.Id(obj) == choice.Id;
				Report((Game.Id(obj) == choice.Id) ? ("抵達 " + choice.Label) : ("遊戲改寫了換樓結果，目前在 " + Game.Text(obj, "title") + "。"));
			}
			catch (Exception error)
			{
				ReportError("換樓", error);
			}
			finally
			{
				inTransition = false;
			}
			if (flag)
			{
				return false;
			}
		}
		if (TryReturnQuest(server))
		{
			return false;
		}
		return !TryQueuedEvent(server);
	}

	private bool TryQueuedEvent(object server)
	{
		if (nextEvent == null)
		{
			return false;
		}
		Choice choice = nextEvent;
		nextEvent = null;
		replaceNextEncounter = false;
		inTransition = true;
		try
		{
			object objA = Game.Read(server, "currentEvent");
			string text = Game.Text(server, "phase");
			startEvent.Invoke(server, new object[2] { choice.Value, false });
			object obj = Game.Read(server, "currentEvent");
			string text2 = Game.Text(server, "phase");
			if (!(Game.Id(obj) == choice.Id))
			{
				if (object.ReferenceEquals(objA, obj) && !(text2 != text))
				{
					goto IL_014d;
				}
				switch (text2)
				{
				case "Event":
				case "Result":
				case "Combat":
				case "GameOver":
					break;
				default:
					goto IL_014d;
				}
			}
			Report((Game.Id(obj) == choice.Id) ? ("已載入事件 " + choice.Label) : ("遊戲處理指定事件後進入 " + text2 + "，目前事件 " + Game.Id(obj) + "。"));
			return true;
			IL_014d:
			Report("遊戲沒有開啟指定事件 " + choice.Label + "。");
		}
		catch (Exception error)
		{
			ReportError("指定事件", error);
		}
		finally
		{
			inTransition = false;
		}
		return false;
	}

	private void Try(string operation, Action action)
	{
		try
		{
			action();
		}
		catch (Exception error)
		{
			ReportError(operation, error);
		}
	}

	private void ReportError(string operation, Exception error)
	{
		Exception baseException = error.GetBaseException();
		notice = operation + "失敗 · " + baseException.Message;
		if (!(baseException is InvalidOperationException) && !(baseException is FormatException))
		{
			base.Logger.LogWarning(error);
		}
	}

	private void Report(string message)
	{
		notice = message;
		base.Logger.LogInfo(message);
	}

	private void RefreshGame()
	{
		broadcast.Invoke(game, null);
	}

	private bool Give(object player, object definition, string affixes)
	{
		object obj = newItem.Invoke(runServer, new object[1] { definition });
		if (obj == null)
		{
			return false;
		}
		if (affixes != null)
		{
			Game.Write(obj, "affixes", affixes);
			Game.Write(obj, "affixAt", 0);
		}
		return (bool)addItem.Invoke(runServer, new object[2] { player, obj });
	}

	private IDictionary ItemsById()
	{
		getItem.Invoke(null, new object[1] { "__workshop_init__" });
		return (IDictionary)Game.Read(Game.TypeOf("Items"), "byId");
	}

	private void DeliverOrder()
	{
		object player = RequirePlayer();
		Preset preset = workOrders.Peek();
		IDictionary dictionary = ItemsById();
		string text = Game.Id(preset.Definition);
		dictionary.Add(text, preset.Definition);
		bool flag = false;
		try
		{
			flag = Give(player, preset.Definition, preset.Affixes);
		}
		finally
		{
			if (!flag)
			{
				dictionary.Remove(text);
			}
		}
		if (!flag)
		{
			nextGrantTime = Time.unscaledTime + 3f;
			notice = "背包暫時放不下自訂裝備。空出位置後會重試。";
			return;
		}
		workOrders.Dequeue();
		registered.Add(text);
		RefreshGame();
		Report("已交付 " + Game.Text(preset.Definition, "name") + " 到背包。");
	}

	private void ClearRun()
	{
		if (registered.Count > 0)
		{
			IDictionary dictionary = ItemsById();
			foreach (string item in registered)
			{
				dictionary.Remove(item);
			}
			registered.Clear();
		}
		runServer = (runPlayer = (equippedTarget = null));
		invincible = false;
		forceCritical = false;
		nextFloor = (nextEvent = null);
		ClearAdventureQueues();
		draftPlayer = null;
	}

	private void SetOpen(bool value)
	{
		if (opened == value)
		{
			return;
		}
		opened = value;
		if (!value)
		{
			if (shield != null)
			{
				shield.SetActive(value: false);
			}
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
			shield.transform.SetParent(base.transform, worldPositionStays: false);
			Canvas component = shield.GetComponent<Canvas>();
			component.renderMode = RenderMode.ScreenSpaceOverlay;
			component.sortingOrder = 32766;
			GameObject gameObject = new GameObject("Surface", typeof(RectTransform), typeof(Image));
			gameObject.transform.SetParent(shield.transform, worldPositionStays: false);
			RectTransform component2 = gameObject.GetComponent<RectTransform>();
			component2.anchorMin = Vector2.zero;
			component2.anchorMax = Vector2.one;
			Vector2 offsetMin = (component2.offsetMax = Vector2.zero);
			component2.offsetMin = offsetMin;
			gameObject.GetComponent<Image>().color = Color.clear;
		}
		shield.SetActive(value: true);
		Try("讀取遊戲資料", delegate
		{
			RefreshCatalog(force: false);
		});
	}

	private void OnDestroy()
	{
		SetOpen(value: false);
		if (active == this)
		{
			active = null;
			if (harmony != null)
			{
				harmony.UnpatchSelf();
			}
			ClearRun();
		}
		if (shield != null)
		{
			UnityEngine.Object.Destroy(shield);
		}
		if (font != null)
		{
			UnityEngine.Object.Destroy(font);
		}
		foreach (Texture2D uiTexture in uiTextures)
		{
			UnityEngine.Object.Destroy(uiTexture);
		}
	}

	private void BindAdventureMethods(Type server, Type player)
	{
		Type type = Game.TypeOf("GameContent");
		Type type2 = Game.TypeOf("QuestDef");
		addTrait = Game.Method(server, "AddTrait", player, typeof(string));
		removeTrait = Game.Method(server, "RemoveTrait", player, typeof(string));
		getCharacter = Game.Method(type, "Character", typeof(string));
		getTrait = Game.Method(type, "Trait", typeof(string));
		learn = Game.Method(server, "Learn", typeof(string));
		questDone = Game.Method(server, "QuestDone", type2);
		stepCount = Game.Method(server, "StepCount", type2);
		xpToNext = Game.Method(type, "XpToNext", typeof(int));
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
		object obj = Player();
		string text = Game.Text(obj, "character");
		if (!force && catalog != null && text == catalogRole)
		{
			return;
		}
		if (text.Length > 0 && packs.HasLocalPack(text) && !packs.Loaded(text))
		{
			if (packs.Read(text))
			{
				base.Logger.LogInfo("Loaded local role events for " + text + ".");
			}
			else
			{
				base.Logger.LogWarning("Could not load the local role events for " + text + ".");
			}
		}
		catalog = new Catalog(text);
		catalogRole = text;
		target = null;
		questChoice = null;
	}

	private static void BeforeTravel(object __instance, out bool __state)
	{
		Workshop workshop = active;
		__state = workshop != null && !workshop.trackingTravel && workshop.nextDepth.HasValue && object.ReferenceEquals(workshop.runServer, __instance) && workshop.Player() != null;
		if (__state)
		{
			workshop.depthBeforeTravel = Game.Number(__instance, "levelsVisited");
			workshop.trackingTravel = true;
		}
	}

	private static void FinishTravel(bool __state)
	{
		if (__state && active != null)
		{
			active.trackingTravel = false;
		}
	}

	private static void BeforeEnterLevel(object __instance)
	{
		Workshop workshop = active;
		if (!(workshop == null) && workshop.trackingTravel && workshop.nextDepth.HasValue && object.ReferenceEquals(workshop.runServer, __instance) && workshop.Player() != null && Game.Number(__instance, "levelsVisited") != workshop.depthBeforeTravel)
		{
			int value = workshop.nextDepth.Value;
			Game.Write(__instance, "levelsVisited", value);
			workshop.nextDepth = null;
			workshop.Report("這次轉移後的探索深度已設為第 " + value + " 層。");
		}
	}

	private void DrawDepth()
	{
		GUILayout.Label("目前探索深度\u3000第 " + Game.Number(runServer, "levelsVisited") + " 層", muted);
		GUILayout.BeginHorizontal();
		nextDepthText = Field("下次樓層數", nextDepthText, 100);
		if (Button("設定下次深度", 145, emphasis: true))
		{
			command = delegate
			{
				RequirePlayer();
				nextDepth = ReadInt(nextDepthText, "下次樓層數", 1, 9999);
				Report("已排程下次轉移後的探索深度：第 " + nextDepth.Value + " 層。");
			};
		}
		if (nextDepth.HasValue)
		{
			GUILayout.Label("已排定第 " + nextDepth.Value + " 層", label);
			if (Button("取消", 94))
			{
				command = delegate
				{
					nextDepth = null;
				};
			}
		}
		GUILayout.FlexibleSpace();
		GUILayout.EndHorizontal();
	}

	private IEnumerable<string> PlayerConditions(object player)
	{
		return ((List<string>)Game.Read(player, "traits")).Where((string id) => Game.Yes(getTrait.Invoke(null, new object[1] { id }), "condition"));
	}

	private void DrawConditions(object player)
	{
		GUILayout.BeginVertical(card);
		GUILayout.BeginHorizontal();
		GUILayout.Label("目前增益與異常", heading);
		if (Button("清除全部可編輯狀態", 205))
		{
			command = delegate
			{
				object own = RequirePlayer();
				string[] array2 = PlayerConditions(own).ToArray();
				foreach (string text2 in array2)
				{
					removeTrait.Invoke(runServer, new object[2] { own, text2 });
				}
				foreach (CombatCondition item in combatConditions.Where((CombatCondition status) => status.Enabled(own)))
				{
					item.Set(own, enabled: false);
				}
				syncStats.Invoke(runServer, new object[1] { own });
				RefreshGame();
				Report("已清除可編輯的增益、異常與戰鬥狀態。");
			};
		}
		GUILayout.EndHorizontal();
		HashSet<string> current = new HashSet<string>(PlayerConditions(player));
		foreach (string id in current)
		{
			object obj = getTrait.Invoke(null, new object[1] { id });
			string text = Game.Text(obj, "name");
			Action callback = delegate
			{
				ChangeCondition(id, add: false);
			};
			DrawConditionRow(text, "移除", callback);
		}
		if (current.Count == 0)
		{
			GUILayout.Label("目前沒有可移除的持續狀態。", muted);
		}
		GUILayout.EndVertical();
		GUILayout.BeginVertical(card);
		GUILayout.Label("戰鬥狀態", heading);
		GUILayout.Label("防禦、暈眩和護盾等狀態會依原本的戰鬥規則消耗或重置。", muted);
		CombatCondition[] array = combatConditions;
		foreach (CombatCondition condition in array)
		{
			bool enabled = condition.Enabled(player);
			DrawConditionRow(condition.Name, enabled ? "移除" : "新增", delegate
			{
				condition.Set(RequirePlayer(), !enabled);
				RefreshGame();
				Report((enabled ? "已移除" : "已新增") + condition.Name + "。");
			});
		}
		GUILayout.EndVertical();
		Pick("新增持續狀態名稱或 ID", catalog.Conditions, (Choice row) => current.Contains(row.Id), delegate(Choice row)
		{
			command = delegate
			{
				ChangeCondition(row.Id, !current.Contains(row.Id));
			};
		});
	}

	private void DrawConditionRow(string name, string action, Action callback)
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(name, label);
		if (Button(action, 94))
		{
			command = callback;
		}
		GUILayout.EndHorizontal();
	}

	private void ChangeCondition(string id, bool add)
	{
		object obj = RequirePlayer();
		MethodInfo methodInfo = (add ? addTrait : removeTrait);
		string text = (string)methodInfo.Invoke(runServer, new object[2] { obj, id });
		syncStats.Invoke(runServer, new object[1] { obj });
		RefreshGame();
		bool flag = PlayerConditions(obj).Contains(id);
		Report((flag == add) ? ((add ? "已新增狀態 " : "已移除狀態 ") + id + "。") : (string.IsNullOrEmpty(text) ? "遊戲沒有套用這個狀態變更。" : text));
	}

	private void DrawCharacters(object player)
	{
		string currentId = Game.Text(player, "character");
		Choice choice = catalog.Characters.FirstOrDefault((Choice row) => row.Id == currentId);
		GUILayout.BeginVertical(card);
		GUILayout.Label("目前角色\u3000" + ((choice == null) ? "自訂角色" : choice.Label), heading);
		GUILayout.Label("套用所選角色的基礎屬性與專屬特質。保留背包、裝備和這局的進度。", muted);
		if (characterChoice != null)
		{
			GUILayout.Label(characterChoice.Label + "\u3000" + Game.Text(characterChoice.Value, "title"), label);
			if (characterChoice.Id != currentId && Button("立即切換角色", 172, emphasis: true))
			{
				Choice selected = characterChoice;
				command = delegate
				{
					SwitchCharacter(selected);
				};
			}
		}
		GUILayout.EndVertical();
		Pick("角色名稱或 ID", catalog.Characters, (Choice row) => object.ReferenceEquals(row, characterChoice), delegate(Choice row)
		{
			characterChoice = row;
		});
	}

	private void SwitchCharacter(Choice selected)
	{
		object obj = RequirePlayer();
		SetRole(obj, selected, preserveTraits: true);
		syncStats.Invoke(runServer, new object[1] { obj });
		ReadPlayerDraft(obj);
		RefreshGame();
		Try("讀取角色事件", delegate
		{
			RefreshCatalog(force: false);
		});
		Report("已切換角色為 " + selected.Label + "。");
	}

	private void SetRole(object own, Choice selected, bool preserveTraits)
	{
		int[] array = Game.Read(selected.Value, "attributes") as int[];
		int[] array2 = Game.Read(own, "attributes") as int[];
		if (array == null || array2 == null || array.Length != array2.Length)
		{
			throw new InvalidOperationException("這名角色沒有可套用的完整屬性。");
		}
		string text = Game.Text(own, "character");
		object obj = (string.IsNullOrEmpty(text) ? null : getCharacter.Invoke(null, new object[1] { text }));
		IEnumerable<string> second = Game.Each(Game.Read(obj, "traits")).OfType<string>();
		List<string> first = (List<string>)Game.Read(own, "traits");
		IEnumerable<string> enumerable = Game.Each(Game.Read(selected.Value, "traits")).OfType<string>();
		List<string> value = (preserveTraits ? first.Except(second).Concat(enumerable).Distinct()
			.ToList() : enumerable.Distinct().ToList());
		Game.Write(own, "character", selected.Id);
		Game.Write(own, "traits", value);
		Game.Write(own, "attributes", (int[])array.Clone());
		Game.Write(own, "sheetAttributes", (int[])array.Clone());
	}

	private object LobbyPlayer()
	{
		if (game == null)
		{
			return null;
		}
		object server = Game.Read(game, "server");
		if (!(Game.Text(server, "phase") == "Lobby"))
		{
			return null;
		}
		return Game.LocalHostPlayer(game, server);
	}

	private void DrawStartingCharacters()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("開局角色", heading);
		GUILayout.Label("可選擇遊戲資料中的全部角色。關閉 F9，照常按準備和開始冒險，就會套用選定的角色。", muted);
		if (Button("一鍵解鎖所有角色", 205, emphasis: true))
		{
			command = UnlockLobbyCharacters;
		}
		if (startingRole != null)
		{
			GUILayout.Label("已選\u3000" + startingRole.Label, label);
			if (Button("取消開局角色", 155))
			{
				command = delegate
				{
					startingRole = null;
					startingServer = null;
				};
			}
		}
		if (characterChoice != null && Button("以「" + characterChoice.Name + "」開局", 235, emphasis: true))
		{
			Choice selected = characterChoice;
			command = delegate
			{
				if (LobbyPlayer() == null)
				{
					throw new InvalidOperationException("請在單人建立角色畫面選擇。");
				}
				startingServer = Game.Read(game, "server");
				startingRole = selected;
				Report("已選定開局角色 " + selected.Label + "。");
			};
		}
		GUILayout.EndVertical();
		Pick("角色名稱或 ID", catalog.Characters, (Choice row) => object.ReferenceEquals(row, characterChoice), delegate(Choice row)
		{
			characterChoice = row;
		});
	}

	private void UnlockLobbyCharacters()
	{
		if (LobbyPlayer() == null || Game.Yes(game, "CloudOn"))
		{
			throw new InvalidOperationException("請在離線單人大廳使用角色解鎖。");
		}
		object profile = Game.Read(game, "profile");
		if (!(Game.Read(profile, "unlockedCharacters") is ICollection<string> { IsReadOnly: false } collection))
		{
			throw new InvalidOperationException("此版本的本機角色清單無法寫入。");
		}
		Type type = Game.TypeOf("GameContent");
		MethodInfo hiddenHere = Game.Method(type, "HiddenHere", typeof(string));
		MethodInfo hasCharacter = Game.Method(profile.GetType(), "HasCharacter", typeof(string));
		string[] array = (from row in catalog.Characters
			select row.Id into id
			where !string.IsNullOrEmpty(id) && !(bool)hiddenHere.Invoke(null, new object[1] { id }) && !(bool)hasCharacter.Invoke(profile, new object[1] { id })
			select id).Distinct(StringComparer.Ordinal).ToArray();
		string[] array2 = array;
		foreach (string item in array2)
		{
			collection.Add(item);
		}
		Report((array.Length == 0) ? "原版選角可顯示的角色皆已解鎖。" : ("已解鎖 " + array.Length + " 名角色。關閉 F9 後即可在原版介面選角。"));
	}

	private static void BeforeStartingAdventure(object __instance)
	{
		Workshop mod = active;
		if (mod == null || mod.startingRole == null || !object.ReferenceEquals(mod.startingServer, __instance))
		{
			return;
		}
		object player = mod.LobbyPlayer();
		if (player != null)
		{
			Choice role = mod.startingRole;
			mod.Try("套用開局角色", delegate
			{
				mod.SetRole(player, role, preserveTraits: false);
				mod.startingRole = null;
				mod.startingServer = null;
				mod.Report("冒險以 " + role.Label + " 開始。");
			});
		}
	}

	private void DrawQuests()
	{
		GUILayout.BeginVertical(card);
		GUILayout.BeginHorizontal();
		GUILayout.Label("已接委託", heading);
		if (Button(showQuestPicker ? "收起接取清單" : "開始接取任務", 184, showQuestPicker))
		{
			showQuestPicker = !showQuestPicker;
		}
		GUILayout.EndHorizontal();
		object[] array = Game.Each(Game.Read(runServer, "OpenQuests")).ToArray();
		if (array.Length == 0)
		{
			GUILayout.Label("這局目前沒有尚未結案的委託。", muted);
		}
		object[] array2 = array;
		foreach (object quest2 in array2)
		{
			bool flag = IsQuestDone(quest2);
			bool flag2 = questReturns.Contains(quest2);
			GUILayout.BeginHorizontal();
			GUILayout.Label(Game.Text(quest2, "title") + "\u3000" + Game.Text(quest2, "giver"), label);
			if (flag2)
			{
				GUILayout.Label("已排定交付劇情", muted, GUILayout.Width(170f));
			}
			else if (Button(flag ? "開啟交付" : "立即完成", 156, emphasis: true))
			{
				command = delegate
				{
					CompleteQuest(quest2);
				};
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndVertical();
		if (!showQuestPicker)
		{
			return;
		}
		HashSet<string> known = Game.Read(runServer, "knowledge") as HashSet<string>;
		Choice[] array3 = catalog.Quests.Where((Choice quest) => known != null && !known.Contains("quest:" + quest.Id) && !known.Contains("quest:" + quest.Id + ":closed")).ToArray();
		if (questChoice != null && array3.Contains(questChoice))
		{
			GUILayout.BeginVertical(card);
			GUILayout.Label(questChoice.Label, heading);
			GUILayout.Label(Game.Text(questChoice.Value, "goal"), muted);
			if (Button("接取這項任務", 175, emphasis: true))
			{
				Choice selected = questChoice;
				command = delegate
				{
					AcceptQuest(selected);
				};
			}
			GUILayout.EndVertical();
		}
		Pick("任務名稱、角色或 ID", array3, (Choice row) => object.ReferenceEquals(questChoice, row), delegate(Choice row)
		{
			questChoice = row;
		});
	}

	private static void AllowExplicitCommission(object __instance, ref bool __result)
	{
		Workshop workshop = active;
		if (workshop != null && workshop.acceptingCommission && object.ReferenceEquals(workshop.runServer, __instance))
		{
			__result = false;
		}
	}

	private void AcceptQuest(Choice selected)
	{
		RequirePlayer();
		HashSet<string> hashSet = Game.Read(runServer, "knowledge") as HashSet<string>;
		string text = "quest:" + selected.Id;
		if (hashSet == null || hashSet.Contains(text) || hashSet.Contains(text + ":closed"))
		{
			throw new InvalidOperationException("這個任務已接下或結案。");
		}
		acceptingCommission = true;
		try
		{
			learn.Invoke(runServer, new object[1] { text });
		}
		finally
		{
			acceptingCommission = false;
		}
		if (!Game.Each(Game.Read(runServer, "OpenQuests")).Any((object quest) => Game.Id(quest) == selected.Id))
		{
			throw new InvalidOperationException("遊戲尚未將它加入已接任務。");
		}
		questChoice = null;
		RefreshGame();
		Report("已接取「" + selected.Name + "」。");
	}

	private bool IsQuestDone(object quest)
	{
		return (bool)questDone.Invoke(runServer, new object[1] { quest });
	}

	private void CompleteQuest(object quest)
	{
		RequirePlayer();
		if (!Game.Each(Game.Read(runServer, "OpenQuests")).Contains(quest))
		{
			throw new InvalidOperationException("這個任務已結案或尚未接下。");
		}
		string text = "quest:" + Game.Id(quest);
		if (!IsQuestDone(quest))
		{
			int num = (int)stepCount.Invoke(stepCount.IsStatic ? null : runServer, new object[1] { quest });
			for (int i = 1; i <= num; i++)
			{
				if (IsQuestDone(quest))
				{
					break;
				}
				learn.Invoke(runServer, new object[1] { text + ":" + i });
			}
			if (!IsQuestDone(quest))
			{
				learn.Invoke(runServer, new object[1] { text + ":done" });
			}
			if (!IsQuestDone(quest))
			{
				throw new InvalidOperationException("遊戲沒有接受任務完成標記。");
			}
		}
		if (Game.Read(quest, "turnIn") != null)
		{
			if (!questReturns.Contains(quest))
			{
				questReturns.Enqueue(quest);
			}
			Report("已完成「" + Game.Text(quest, "title") + "」的目標。交付劇情會在探索交界開始。");
			if (Game.Text(runServer, "phase") == "Explore")
			{
				TryReturnQuest(runServer);
			}
		}
		else
		{
			Report("已完成「" + Game.Text(quest, "title") + "」。");
		}
		RefreshGame();
	}

	private bool TryReturnQuest(object server)
	{
		while (questReturns.Count > 0)
		{
			object obj = questReturns.Dequeue();
			if (!Game.Each(Game.Read(server, "OpenQuests")).Contains(obj) || !IsQuestDone(obj))
			{
				continue;
			}
			object obj2 = Game.Read(obj, "turnIn");
			if (obj2 == null)
			{
				continue;
			}
			inTransition = true;
			try
			{
				startEvent.Invoke(server, new object[2] { obj2, false });
				if (!object.ReferenceEquals(Game.Read(server, "currentEvent"), obj2))
				{
					Report("目標已完成，遊戲未開啟「" + Game.Text(obj, "title") + "」的交付劇情。");
					continue;
				}
				learn.Invoke(server, new object[1] { "quest:" + Game.Id(obj) + ":closed" });
				Report("已開啟「" + Game.Text(obj, "title") + "」的交付劇情。");
				return true;
			}
			catch (Exception error)
			{
				ReportError("開啟任務交付", error);
			}
			finally
			{
				inTransition = false;
			}
		}
		return false;
	}

	private void DrawBench()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("自訂物品", heading);
		GUILayout.Label("選一件遊戲物品當底材，再指定數值、技能與詞條。工作檯沒有製作點數或技能名額。", muted);
		if (template != null)
		{
			GUILayout.BeginHorizontal();
			buildName = Field("自訂名稱", buildName, 0);
			GUILayout.Label(template.Label, muted, GUILayout.Width(320f));
			GUILayout.EndHorizontal();
			buildDescription = Field("物品說明", buildDescription, 0);
		}
		GUILayout.BeginHorizontal();
		for (int i = 0; i < benchTabs.Length; i++)
		{
			if (Button(benchTabs[i], 130, benchTab == i))
			{
				benchTab = i;
			}
		}
		GUILayout.FlexibleSpace();
		if (template != null && Button((Player() == null) ? "排入開局背包" : "製作並放入背包", 184, emphasis: true))
		{
			command = QueuePreset;
		}
		GUILayout.EndHorizontal();
		if (workOrders.Count > 0)
		{
			GUILayout.Label("待交付 " + workOrders.Count + " 件\u3000下一件 " + Game.Text(workOrders.Peek().Definition, "name"), label);
			if (Button("清除待交付裝備", 180))
			{
				command = delegate
				{
					workOrders.Clear();
					Report("已清除待交付裝備。");
				};
			}
		}
		GUILayout.EndVertical();
		if (benchTab == 0 || template == null)
		{
			Pick("底材名稱或 ID", catalog.Items, (Choice row) => object.ReferenceEquals(template, row), SelectTemplate);
		}
		else if (benchTab == 1)
		{
			DrawGearFields();
		}
		else if (benchTab == 2)
		{
			Pick("技能名稱或 ID", catalog.Skills, (Choice row) => buildSkills.Contains(row.Id), delegate(Choice row)
			{
				Toggle(buildSkills, row.Id);
			});
		}
		else
		{
			Pick("自訂詞條名稱或 ID", catalog.Affixes, (Choice row) => buildAffixes.Contains(row.Id), delegate(Choice row)
			{
				Toggle(buildAffixes, row.Id);
			});
		}
	}

	private static void Toggle(HashSet<string> set, string id)
	{
		if (!set.Add(id))
		{
			set.Remove(id);
		}
	}

	private void SelectTemplate(Choice row)
	{
		if (object.ReferenceEquals(template, row))
		{
			return;
		}
		template = row;
		buildName = row.Name + "（自訂）";
		buildDescription = Game.Text(row.Value, "description");
		buildFields.Clear();
		FieldInfo[] array = EditableFields();
		foreach (FieldInfo fieldInfo in array)
		{
			buildFields.Add(fieldInfo.Name, DisplayValue(fieldInfo.GetValue(row.Value)));
		}
		buildFields["personal"] = "否";
		buildFields["locked"] = "否";
		buildFields["cgOwner"] = "";
		buildFields["worksFor"] = "";
		buildFields["sharedWith"] = "";
		int[] array2 = Game.Read(row.Value, "attrBonus") as int[];
		for (int j = 0; j < gearAttributes.Length; j++)
		{
			gearAttributes[j] = ((array2 != null && j < array2.Length) ? array2[j] : 0).ToString(CultureInfo.InvariantCulture);
		}
		buildAffixes.Clear();
		buildSkills.Clear();
		if (Game.Read(row.Value, "skills") is string[] source)
		{
			buildSkills.UnionWith(source.Where((string skill) => !string.IsNullOrEmpty(skill)));
		}
		benchTab = 1;
	}

	private static FieldInfo[] EditableFields()
	{
		return (from field in Game.TypeOf("ItemDef").GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			where !field.IsInitOnly && field.Name != "id" && field.Name != "name" && field.Name != "description" && field.Name != "skills" && field.Name != "attrBonus" && (field.FieldType.IsEnum || field.FieldType == typeof(int) || field.FieldType == typeof(float) || field.FieldType == typeof(string) || field.FieldType == typeof(string[]) || field.FieldType == typeof(bool))
			orderby (Array.IndexOf(commonFields, field.Name) >= 0) ? Array.IndexOf(commonFields, field.Name) : int.MaxValue, field.Name
			select field).ToArray();
	}

	private void DrawGearFields()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("裝備屬性加成", heading);
		DrawGrid(attributes, gearAttributes, 0);
		GUILayout.Label("物品欄位", heading);
		fieldFilter = Field("篩選欄位", fieldFilter, 0);
		FieldInfo[] array = EditableFields();
		foreach (FieldInfo fieldInfo in array)
		{
			int num = Array.IndexOf(commonFields, fieldInfo.Name);
			string text = ((num < 0) ? fieldInfo.Name : commonLabels[num]);
			if ((text + " " + fieldInfo.Name).IndexOf(fieldFilter, StringComparison.OrdinalIgnoreCase) < 0)
			{
				continue;
			}
			GUILayout.BeginHorizontal();
			GUILayout.Label(text, label, GUILayout.Width(180f));
			Type fieldType = fieldInfo.FieldType;
			string text2 = buildFields[fieldInfo.Name];
			if (fieldType == typeof(bool) || fieldType.IsEnum)
			{
				string[] array2 = (fieldType.IsEnum ? Enum.GetNames(fieldType) : new string[2] { "否", "是" });
				if (Button(text2 + "  ›", 220))
				{
					buildFields[fieldInfo.Name] = array2[(Array.IndexOf(array2, text2) + 1) % array2.Length];
				}
				GUILayout.FlexibleSpace();
			}
			else
			{
				buildFields[fieldInfo.Name] = GUILayout.TextField(text2, input, GUILayout.ExpandWidth(expand: true));
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndVertical();
	}

	private void QueuePreset()
	{
		if (game == null || !Game.Guest(game) || template == null)
		{
			throw new InvalidOperationException("請在離線單人模式選擇物品底材。");
		}
		if (string.IsNullOrWhiteSpace(buildName))
		{
			throw new FormatException("請填寫物品名稱。");
		}
		object obj = Activator.CreateInstance(Game.TypeOf("ItemDef"), nonPublic: true);
		FieldInfo[] array = EditableFields();
		foreach (FieldInfo fieldInfo in array)
		{
			fieldInfo.SetValue(obj, Parse(fieldInfo, buildFields[fieldInfo.Name], fieldInfo.GetValue(template.Value)));
		}
		int[] value2 = gearAttributes.Select((string value, int index) => ReadInt(value, attributes[index], -99999, 99999)).ToArray();
		Game.Write(obj, "attrBonus", value2);
		Game.Write(obj, "id", "workshop_" + Guid.NewGuid().ToString("N"));
		Game.Write(obj, "name", buildName.Trim());
		Game.Write(obj, "description", buildDescription);
		Game.Write(obj, "skills", buildSkills.ToArray());
		workOrders.Enqueue(new Preset(obj, string.Join(",", buildAffixes.ToArray())));
		nextGrantTime = 0f;
		Report("已排入背包交付 · " + buildName.Trim());
	}

	private static string DisplayValue(object value)
	{
		if (value is bool)
		{
			if (!(bool)value)
			{
				return "否";
			}
			return "是";
		}
		if (value is string[])
		{
			return string.Join(", ", (string[])value);
		}
		return Convert.ToString(value, CultureInfo.InvariantCulture);
	}

	private static object Parse(FieldInfo field, string value, object original)
	{
		if (value == DisplayValue(original))
		{
			if (!(original is Array))
			{
				return original;
			}
			return ((Array)original).Clone();
		}
		Type fieldType = field.FieldType;
		if (fieldType == typeof(string))
		{
			return value.Trim();
		}
		if (fieldType == typeof(string[]))
		{
			return Ids(value).ToArray();
		}
		if (fieldType == typeof(bool))
		{
			return value == "是";
		}
		if (fieldType.IsEnum)
		{
			return Enum.Parse(fieldType, value);
		}
		if (fieldType == typeof(int))
		{
			return ReadInt(value, field.Name, -99999, 99999);
		}
		if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || float.IsNaN(result) || Math.Abs(result) > 99999f)
		{
			throw new FormatException(field.Name + "請輸入 -99999 到 99999 間的數字。");
		}
		return result;
	}

	private static void TrainingMenuBuilt(object __instance)
	{
		GameObject gameObject = Game.Read(__instance, "menuRoot") as GameObject;
		Button button = Game.Read(__instance, "hostButton") as Button;
		if (gameObject == null || button == null || gameObject.transform.Find("WorkshopTraining") != null)
		{
			return;
		}
		GameObject gameObject2 = UnityEngine.Object.Instantiate(button.gameObject, gameObject.transform, worldPositionStays: false);
		gameObject2.name = "WorkshopTraining";
		Button component = gameObject2.GetComponent<Button>();
		Text[] componentsInChildren = gameObject2.GetComponentsInChildren<Text>(includeInactive: true);
		foreach (Text text in componentsInChildren)
		{
			text.text = "Level 0  訓練木樁";
		}
		LayoutElement layoutElement = gameObject2.GetComponent<LayoutElement>() ?? gameObject2.AddComponent<LayoutElement>();
		layoutElement.ignoreLayout = false;
		layoutElement.minHeight = 44f;
		layoutElement.preferredHeight = 44f;
		layoutElement.flexibleWidth = 1f;
		Transform parent = button.transform;
		while (parent.parent != null && parent.parent != gameObject.transform)
		{
			parent = parent.parent;
		}
		gameObject2.transform.SetSiblingIndex(parent.GetSiblingIndex() + 1);
		component.onClick = new Button.ButtonClickedEvent();
		component.onClick.AddListener(delegate
		{
			Workshop mod = active;
			if (mod != null && !mod.launchingTraining)
			{
				mod.Try("開啟 Level 0 訓練", delegate
				{
					mod.BeginMenuTraining(__instance);
				});
			}
		});
	}

	private void BeginMenuTraining(object ui)
	{
		if (game == null || !Game.Guest(game) || Game.Yes(game, "inSession"))
		{
			throw new InvalidOperationException("請在訪客主選單使用訓練入口。");
		}
		launchingTraining = true;
		StartCoroutine(LaunchMenuTraining(ui));
	}

	private IEnumerator LaunchMenuTraining(object ui)
	{
		try
		{
			Game.Method(ui.GetType(), "OnHostClicked").Invoke(ui, null);
			float deadline = Time.unscaledTime + 30f;
			bool readySent = false;
			float readyTime = 0f;
			float nextAdventureAttempt = 0f;
			while (Time.unscaledTime < deadline)
			{
				if (game == null || !Game.Guest(game))
				{
					yield break;
				}
				object server = Game.Read(game, "server");
				object player = Game.LocalHostPlayer(game, server);
				string phase = Game.Text(server, "phase");
				if (player != null && phase == "Lobby")
				{
					if (!readySent)
					{
						Game.Method(game.GetType(), "SetReady", typeof(bool)).Invoke(game, new object[1] { true });
						readySent = true;
						readyTime = Time.unscaledTime;
					}
					if (Time.unscaledTime - readyTime > 0.7f && Time.unscaledTime >= nextAdventureAttempt && Game.Yes(game, "LocalReady"))
					{
						Game.Method(game.GetType(), "StartAdventure").Invoke(game, null);
						nextAdventureAttempt = Time.unscaledTime + 1.5f;
					}
				}
				else if (player != null && phase != "GameOver" && phase != "" && phase != "Combat")
				{
					if (Game.Id(Game.Read(server, "level")) != "level0")
					{
						travel.Invoke(server, new object[1] { "level0" });
					}
					runServer = server;
					runPlayer = player;
					trainingDummyHealth = ReadInt(dummyHealthInput, "木樁血量", 1, 1000000000);
					trainingDummyArmor = ReadInt(dummyArmorInput, "木樁防禦", 0, 100);
					StartTraining(server, dummyCount);
					if (TrainingOn(server))
					{
						RefreshGame();
					}
					yield break;
				}
				yield return null;
			}
			Report("訓練開局逾時。請確認已回到訪客主選單。");
		}
		finally
		{
			launchingTraining = false;
		}
	}

	private void BindCombatTest(Type server, Type player)
	{
		Type type = Game.TypeOf("GameServer+Enemy");
		trainingEnemyDef = Game.TypeOf("EnemyDef");
		startTrainingCombat = Game.Method(server, "StartCombat", typeof(string[]), Game.TypeOf("Aftermath"), typeof(string), typeof(List<>).MakeGenericType(player));
		finishDummyTurn = Game.Method(server, "EndEnemyAction", type);
		trainingLog = Game.Method(server, "Log", typeof(string));
		Patch(startEvent, "BeforeTrainingEvent");
		Patch(Game.Method(type, "set_hp", typeof(int)), "ProtectTrainingDummy");
		Patch(Game.Method(server, "EnemyAct", type), "SkipTrainingEnemyAttack");
		Patch(Game.Method(server, "ExtraEnemies", typeof(int), typeof(int), typeof(int)), "NoTrainingReinforcements");
		Patch(Game.Method(server, "ClearCombat"), "ClearTrainingCombat");
		Patch(Game.Method(server, "MoreMods6666", type), "SkipTrainingFloorModifier");
		Patch(Game.Method(server, "Blacken6666", type), "SkipTrainingFloorModifier");
		harmony.Patch(Game.Method(server, "RollEnemyMods", typeof(int), trainingEnemyDef), null, Hook("ClearTrainingMods"));
		harmony.Patch(Game.Method(server, "LnyRoundStart"), null, Hook("RefillTrainingRound"));
		harmony.Patch(Game.Method(server, "FleeDC"), null, Hook("TrainingFleeDifficulty"));
	}

	private void DrawCombatTest()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("傷害數據測試", heading);
		GUILayout.Label("主選單可直接進入 Level 0 木樁戰。木樁不出手，最低保留 1 點體力。逃離難度為 0。", label);
		GUILayout.BeginHorizontal();
		GUILayout.Label("木樁數量", label, GUILayout.Width(100f));
		for (int i = 1; i <= 8; i++)
		{
			if (Button(i.ToString(), 42, i == dummyCount))
			{
				dummyCount = i;
			}
		}
		GUILayout.EndHorizontal();
		dummyHealthInput = Field("木樁血量", dummyHealthInput, 0);
		dummyArmorInput = Field("木樁防禦", dummyArmorInput, 0);
		dummyRefill = GUILayout.Toggle(dummyRefill, "每回合開始時回滿血量");
		if (!dummyRefill)
		{
			GUILayout.Label("關閉回滿後，木樁保留受到的傷害，最低維持 1 點體力。", muted);
		}
		if (TrainingOn(runServer))
		{
			GUILayout.Label("木樁戰進行中，可立即套用數量與數值。", muted);
			if (Button("立即套用到目前木樁", 205, emphasis: true))
			{
				command = delegate
				{
					RequirePlayer();
					int num2 = ReadInt(dummyHealthInput, "木樁血量", 1, 1000000000);
					int num3 = ReadInt(dummyArmorInput, "木樁防禦", 0, 100);
					trainingDummyHealth = num2;
					trainingDummyArmor = num3;
					trainingDummyRefill = dummyRefill;
					ResizeTraining(runServer, dummyCount);
					foreach (object item in Game.Each(Game.Read(runServer, "enemies")).Where(TrainingDummy))
					{
						Game.Write(item, "maxHp", num2);
						Game.Write(item, "hp", num2);
						Game.Write(Game.Read(item, "def"), "armorClass", num3);
						Game.Write(item, "acBonus", 0);
					}
					RefreshGame();
					Report("已套用木樁設定，體力已回滿。");
				};
			}
			if (Button("只回滿目前木樁", 160))
			{
				command = delegate
				{
					RequirePlayer();
					FillDummies(runServer);
					RefreshGame();
					Report("木樁已回滿。");
				};
			}
			GUILayout.EndVertical();
			return;
		}
		GUILayout.BeginHorizontal();
		if (Button((queuedDummyCount > 0) ? "更新排程" : "啟用下一場木樁戰", 205, emphasis: true))
		{
			command = delegate
			{
				RequirePlayer();
				int num = ReadInt(dummyHealthInput, "木樁血量", 1, 1000000000);
				queuedDummyCount = dummyCount;
				queuedDummyHealth = num;
				queuedDummyArmor = ReadInt(dummyArmorInput, "木樁防禦", 0, 100);
				queuedDummyRefill = dummyRefill;
				Report("下一個事件將進入 " + queuedDummyCount + " 個木樁的戰鬥測試。");
			};
		}
		if (queuedDummyCount > 0)
		{
			GUILayout.Label("已排定 " + queuedDummyCount + " 個木樁，血量 " + queuedDummyHealth + "，回滿 " + (queuedDummyRefill ? "開" : "關"), muted);
			if (Button("取消排程", 110))
			{
				command = delegate
				{
					queuedDummyCount = 0;
					Report("已取消木樁戰排程。");
				};
			}
		}
		GUILayout.EndHorizontal();
		if (TrainingOn(runServer))
		{
			GUILayout.Label("木樁戰進行中。用戰鬥選單的「逃跑」離場。", muted);
		}
		GUILayout.EndVertical();
	}

	private static bool BeforeTrainingEvent(object __instance, object __0)
	{
		Workshop workshop = active;
		if (workshop == null || workshop.startingTraining || workshop.queuedDummyCount == 0 || __0 == null || !object.ReferenceEquals(workshop.runServer, __instance) || workshop.Player() == null || Game.Text(__instance, "phase") == "Combat")
		{
			return true;
		}
		int count = workshop.queuedDummyCount;
		workshop.queuedDummyCount = 0;
		try
		{
			workshop.trainingDummyHealth = workshop.queuedDummyHealth;
			workshop.trainingDummyArmor = workshop.queuedDummyArmor;
			workshop.trainingDummyRefill = workshop.queuedDummyRefill;
			workshop.StartTraining(__instance, count);
			return !workshop.TrainingOn(__instance);
		}
		catch (Exception error)
		{
			workshop.ReportError("開啟木樁戰鬥", error);
			return Game.Text(__instance, "phase") != "Combat";
		}
	}

	private void StartTraining(object server, int count)
	{
		string[] array = new string[count];
		for (int i = 0; i < count; i++)
		{
			array[i] = Game.Id(MakeTrainingDef(i + 1));
		}
		trainingServer = server;
		startingTraining = true;
		lastDummyRound = -1;
		try
		{
			startTrainingCombat.Invoke(server, new object[4] { array, null, "傷害數據測試", null });
		}
		finally
		{
			startingTraining = false;
			if (Game.Text(server, "phase") != "Combat")
			{
				trainingServer = null;
			}
		}
		if (object.ReferenceEquals(trainingServer, server))
		{
			ResizeTraining(server, count);
			InitializeDummies(server, trainingDummyHealth);
			trainingLog.Invoke(server, new object[1] { "【傷害數據測試】" + count + " 個木樁就位。逃離難度 0。" });
			Report("已進入木樁戰。");
		}
	}

	private object MakeTrainingDef(int index)
	{
		IDictionary dictionary = (IDictionary)Game.Read(Game.TypeOf("GameContent"), "enemies");
		string text = "workshop_training_dummy_" + index;
		object obj = Activator.CreateInstance(trainingEnemyDef);
		Game.Write(obj, "id", text);
		Game.Write(obj, "name", "測試木樁 " + index);
		Game.Write(obj, "description", "用於觀察傷害與技能效果的木樁。");
		Game.Write(obj, "hp", trainingDummyHealth);
		Game.Write(obj, "armorClass", trainingDummyArmor);
		Game.Write(obj, "attackTexts", new string[1] { "維持不動。" });
		dictionary[text] = obj;
		return obj;
	}

	private void ResizeTraining(object server, int count)
	{
		ResizeTrainingCore(server, count, delegate(int index)
		{
			object value = MakeTrainingDef(index);
			object result = Activator.CreateInstance(Game.TypeOf("GameServer+Enemy"));
			Game.Write(result, "def", value);
			Game.Write(result, "name", Game.Text(value, "name"));
			Game.Write(result, "maxHp", trainingDummyHealth);
			Game.Write(result, "hp", trainingDummyHealth);
			return result;
		}, () => Activator.CreateInstance(Game.TypeOf("GameServer+Turn")));
	}

	private void ResizeTrainingCore(object server, int count, Func<int, object> createEnemy, Func<object> createTurn)
	{
		if (!TrainingOn(server) || count < 1 || count > 8)
		{
			throw new InvalidOperationException("目前不是木樁戰。");
		}
		IList list = (IList)Game.Read(server, "enemies");
		IList list2 = (IList)Game.Read(server, "order");
		if (Game.Each(list).Any((object e) => !TrainingDummy(e)))
		{
			throw new InvalidOperationException("場上有非木樁敵人，無法調整。");
		}
		while (list.Count > count)
		{
			object objB = list[list.Count - 1];
			int num = Game.Number(server, "turnIndex");
			for (int num2 = list2.Count - 1; num2 >= 0; num2--)
			{
				if (object.ReferenceEquals(Game.Read(list2[num2], "enemy"), objB))
				{
					if (num2 == num)
					{
						throw new InvalidOperationException("木樁正在行動，請稍後再套用。");
					}
					list2.RemoveAt(num2);
					if (num2 < num)
					{
						Game.Write(server, "turnIndex", --num);
					}
				}
			}
			list.RemoveAt(list.Count - 1);
		}
		while (list.Count < count)
		{
			int arg = list.Count + 1;
			object value = createEnemy(arg);
			object value2 = createTurn();
			Game.Write(value2, "enemy", value);
			list.Add(value);
			list2.Add(value2);
		}
	}

	private bool TrainingOn(object server)
	{
		if (server != null && object.ReferenceEquals(trainingServer, server))
		{
			if (!startingTraining)
			{
				return Game.Text(server, "phase") == "Combat";
			}
			return true;
		}
		return false;
	}

	private static void ClearTrainingCombat(object __instance)
	{
		Workshop workshop = active;
		if (workshop != null && !workshop.startingTraining && object.ReferenceEquals(workshop.trainingServer, __instance))
		{
			workshop.trainingServer = null;
		}
	}

	private static bool TrainingDef(object definition)
	{
		return Game.Id(definition).StartsWith("workshop_training_dummy_", StringComparison.Ordinal);
	}

	private static bool TrainingDummy(object enemy)
	{
		return TrainingDef(Game.Read(enemy, "def"));
	}

	private static bool SkipTrainingFloorModifier(object __0)
	{
		return !TrainingDummy(__0);
	}

	private static void ClearTrainingMods(object __1, IList __result)
	{
		if (TrainingDef(__1))
		{
			__result?.Clear();
		}
	}

	private static bool NoTrainingReinforcements(object __instance, ref int __result)
	{
		if (active == null || !active.startingTraining || !active.TrainingOn(__instance))
		{
			return true;
		}
		__result = 0;
		return false;
	}

	private static void ProtectTrainingDummy(object __instance, ref int __0)
	{
		if (TrainingDummy(__instance))
		{
			__0 = Math.Max(1, Math.Min(Game.Number(__instance, "maxHp"), __0));
		}
	}

	private static bool SkipTrainingEnemyAttack(object __instance, object __0, ref bool __result)
	{
		Workshop workshop = active;
		if (workshop == null || !workshop.TrainingOn(__instance) || !TrainingDummy(__0))
		{
			return true;
		}
		workshop.finishDummyTurn.Invoke(__instance, new object[1] { __0 });
		__result = false;
		return false;
	}

	private static void RefillTrainingRound(object __instance)
	{
		Workshop workshop = active;
		if (!(workshop == null) && workshop.TrainingOn(__instance) && workshop.trainingDummyRefill)
		{
			int num = Game.Number(__instance, "round");
			if (num != workshop.lastDummyRound)
			{
				workshop.lastDummyRound = num;
				FillDummies(__instance);
			}
		}
	}

	private static void InitializeDummies(object server, int health)
	{
		foreach (object item in Game.Each(Game.Read(server, "enemies")).Where(TrainingDummy))
		{
			Game.Write(item, "maxHp", health);
			Game.Write(item, "hp", health);
		}
	}

	private static void FillDummies(object server)
	{
		foreach (object item in Game.Each(Game.Read(server, "enemies")).Where(TrainingDummy))
		{
			int num = Game.Number(item, "maxHp");
			Game.Write(item, "hp", num);
		}
	}

	private static void TrainingFleeDifficulty(object __instance, ref int __result)
	{
		if (active != null && active.TrainingOn(__instance))
		{
			__result = 0;
		}
	}

	private void OnGUI()
	{
		if (!opened)
		{
			return;
		}
		if (font == null)
		{
			CreateStyles();
		}
		float num = Mathf.Clamp(Mathf.Min((float)Screen.width / 1040f, (float)Screen.height / 680f), 0.45f, 1.45f);
		Matrix4x4 matrix = GUI.matrix;
		int num2 = GUI.depth;
		GUI.matrix = Matrix4x4.Scale(new Vector3(num, num, 1f));
		GUI.depth = -100;
		float num3 = Mathf.Min(1240f, (float)Screen.width / num - 28f);
		float height = (float)Screen.height / num - 32f;
		GUI.DrawTexture(new Rect(0f, 0f, (float)Screen.width / num, (float)Screen.height / num), shell.normal.background);
		GUILayout.BeginArea(new Rect(((float)Screen.width / num - num3) / 2f, 16f, num3, height), shell);
		GUILayout.BeginHorizontal();
		GUILayout.Label("後室創造工作檯", title);
		GUILayout.FlexibleSpace();
		GUILayout.Label((Player() != null) ? "離線單人冒險" : "離線單人 · 開局準備", muted, GUILayout.Width(145f), GUILayout.Height(36f));
		if (Button("關閉  F9", 104))
		{
			SetOpen(value: false);
		}
		GUILayout.EndHorizontal();
		GUILayout.Space(8f);
		GUILayout.BeginHorizontal();
		for (int i = 0; i < tabs.Length; i++)
		{
			if (Button(tabs[i], 0, tab == i))
			{
				tab = i;
				scroll = Vector2.zero;
			}
		}
		GUILayout.EndHorizontal();
		GUILayout.Space(10f);
		scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(expand: true));
		if (tab == 6)
		{
			if (Player() != null)
			{
				DrawCombatTest();
			}
			else
			{
				GUILayout.Label("開始單人冒險後即可使用這一頁。", label);
			}
		}
		else if (catalog == null)
		{
			if (Button("重新讀取遊戲資料", 180))
			{
				command = delegate
				{
					RefreshCatalog(force: true);
				};
			}
		}
		else if (tab == 4)
		{
			DrawBench();
		}
		else
		{
			object obj = Player();
			if (obj == null)
			{
				object obj2 = LobbyPlayer();
				if (tab == 0 && obj2 != null)
				{
					DrawStartingCharacters();
				}
				else
				{
					GUILayout.Label("開始單人冒險後即可使用這一頁。", label);
				}
			}
			else if (tab == 0)
			{
				DrawPlayer(obj);
			}
			else if (tab == 1)
			{
				DrawSpawn();
			}
			else if (tab == 2)
			{
				DrawAffix(obj);
			}
			else if (tab == 3)
			{
				DrawTravel();
			}
			else
			{
				DrawQuests();
			}
		}
		GUILayout.EndScrollView();
		GUILayout.Label(notice ?? "F9 可隨時開關。開局前可先準備自訂裝備。", muted, GUILayout.MinHeight(26f));
		GUILayout.EndArea();
		GUI.matrix = matrix;
		GUI.depth = num2;
	}

	private void DrawPlayer(object player)
	{
		GUILayout.BeginHorizontal();
		if (Button("數值", 130, playerTab == 0))
		{
			playerTab = 0;
		}
		if (Button("增益與異常", 145, playerTab == 1))
		{
			playerTab = 1;
		}
		if (Button("切換角色", 130, playerTab == 2))
		{
			playerTab = 2;
		}
		GUILayout.EndHorizontal();
		if (playerTab == 1)
		{
			DrawConditions(player);
			return;
		}
		if (playerTab == 2)
		{
			DrawCharacters(player);
			return;
		}
		if (!object.ReferenceEquals(draftPlayer, player))
		{
			ReadPlayerDraft(player);
		}
		GUILayout.BeginVertical(card);
		GUILayout.BeginHorizontal();
		GUILayout.Label("生存狀態", heading);
		GUILayout.FlexibleSpace();
		if (Button(invincible ? "無敵  開啟中" : "開啟無敵", 145, invincible))
		{
			command = delegate
			{
				RequirePlayer();
				invincible = !invincible;
				Report(invincible ? "無敵已開啟。" : "無敵已關閉。");
			};
		}
		if (Button(forceCritical ? "擲骰大成功  開啟中" : "擲骰必定大成功", 175, forceCritical))
		{
			command = delegate
			{
				RequirePlayer();
				forceCritical = !forceCritical;
				Report(forceCritical ? "角色擲骰大成功已開啟。" : "角色擲骰大成功已關閉。");
			};
		}
		if (Button("回滿生命與理智", 165))
		{
			command = delegate
			{
				object player2 = RequirePlayer();
				Game.Write(player2, "hp", Game.Number(player2, "MaxHpNow"));
				Game.Write(player2, "sanity", Game.Number(player2, "MaxSanityNow"));
				ReadPlayerDraft(player2);
				RefreshGame();
				Report("已回滿生命與理智。");
			};
		}
		GUILayout.EndHorizontal();
		GUILayout.Label("目前生命 " + Game.Number(player, "hp") + " / " + Game.Number(player, "MaxHpNow") + "    理智 " + Game.Number(player, "sanity") + " / " + Game.Number(player, "MaxSanityNow"), muted);
		DrawGrid(playerLabels, playerDraft, attributes.Length);
		GUILayout.EndVertical();
		GUILayout.BeginVertical(card);
		GUILayout.Label("六項基礎屬性", heading);
		DrawGrid(attributes, playerDraft, 0);
		GUILayout.BeginHorizontal();
		if (Button("讀取目前數值", 152))
		{
			command = delegate
			{
				ReadPlayerDraft(RequirePlayer());
			};
		}
		if (Button("套用全部變更", 152, emphasis: true))
		{
			command = ApplyPlayer;
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	private void ReadPlayerDraft(object player)
	{
		int[] source = (int[])Game.Read(player, "attributes");
		playerDraft = (from value in source.Take(attributes.Length).Concat(playerFields.Select((string name) => Game.Number(player, name)))
			select value.ToString(CultureInfo.InvariantCulture)).ToArray();
		draftPlayer = player;
	}

	private void ApplyPlayer()
	{
		object obj = RequirePlayer();
		int[] array = (int[])((int[])Game.Read(obj, "attributes")).Clone();
		int[] array2 = playerDraft.Select((string value, int index) => ReadInt(value, (index < attributes.Length) ? attributes[index] : playerLabels[index - attributes.Length], (index == attributes.Length + playerFields.Length - 1) ? 1 : 0, 99999)).ToArray();
		for (int i = 0; i < attributes.Length; i++)
		{
			array[i] = array2[i];
		}
		Game.Write(obj, "attributes", array);
		int num = array2[attributes.Length + playerFields.Length - 1];
		if (num != Game.Number(obj, "level"))
		{
			Game.Write(obj, "level", num);
			int num2 = (int)xpToNext.Invoke(null, new object[1] { num });
			Game.Write(obj, "xp", Math.Min(Game.Number(obj, "xp"), num2 - 1));
		}
		syncStats.Invoke(runServer, new object[1] { obj });
		for (int j = 0; j < playerFields.Length - 1; j++)
		{
			int num3 = array2[j + attributes.Length];
			if (j == 0)
			{
				num3 = Math.Min(num3, Game.Number(obj, "MaxHpNow"));
			}
			if (j == 1)
			{
				num3 = Math.Min(num3, Game.Number(obj, "MaxSanityNow"));
			}
			Game.Write(obj, playerFields[j], num3);
		}
		ReadPlayerDraft(obj);
		RefreshGame();
		Report("已套用角色數值。無敵開啟時會保護生命和理智。");
	}

	private void DrawSpawn()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("新增到背包", heading);
		GUILayout.Label((spawn == null) ? "從下方選擇物品" : spawn.Label, label);
		if (spawn != null)
		{
			GUILayout.Label(Game.Text(spawn.Value, "description"), muted);
			GUILayout.BeginHorizontal();
			quantity = Field("數量", quantity, 80);
			if (Button("加入背包", 154, emphasis: true))
			{
				command = delegate
				{
					object player = RequirePlayer();
					int num = ReadInt(quantity, "數量", 1, 999);
					int i = 0;
					try
					{
						for (; i < num; i++)
						{
							if (!Give(player, spawn.Value, null))
							{
								break;
							}
						}
					}
					finally
					{
						if (i > 0)
						{
							RefreshGame();
						}
					}
					Report("已加入 " + i + " / " + num + " 個「" + spawn.Name + "」。" + ((i < num) ? " 背包沒有足夠空間。" : ""));
				};
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndVertical();
		Pick("物品名稱或 ID", catalog.Items, (Choice row) => object.ReferenceEquals(spawn, row), delegate(Choice row)
		{
			spawn = row;
		});
	}

	private void DrawAffix(object player)
	{
		object[] array = Weapons(player).ToArray();
		if (!array.Contains(equippedTarget))
		{
			equippedTarget = null;
		}
		GUILayout.BeginVertical(card);
		GUILayout.Label("背包與已裝備武器", heading);
		if (array.Length == 0)
		{
			GUILayout.Label("目前沒有武器。可在物品生成頁加入一把。", muted);
		}
		for (int i = 0; i < array.Length; i++)
		{
			object obj = array[i];
			object obj2 = getItem.Invoke(null, new object[1] { Game.Id(obj) });
			if (Button(i + 1 + "  " + Game.Text(obj2, "name") + "  [" + Game.Id(obj) + "]", 0, object.ReferenceEquals(obj, equippedTarget)))
			{
				equippedTarget = obj;
				depth = Game.Text(obj, "affixAt");
			}
		}
		GUILayout.EndVertical();
		if (equippedTarget == null)
		{
			return;
		}
		List<string> list = Ids(Game.Text(equippedTarget, "affixes"));
		GUILayout.BeginVertical(card);
		GUILayout.Label("目前詞條", heading);
		if (list.Count == 0)
		{
			GUILayout.Label("這把武器沒有詞條。", muted);
		}
		foreach (string id in list)
		{
			Choice[] affixes = catalog.Affixes;
			Func<Choice, bool> predicate = (Choice row) => row.Id == id;
			Choice choice = affixes.FirstOrDefault(predicate);
			GUILayout.BeginHorizontal();
			GUILayout.Label((choice == null) ? id : choice.Label, label);
			if (Button("移除", 94))
			{
				command = delegate
				{
					EditAffix(id, add: false);
				};
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.BeginHorizontal();
		depth = Field("生成深度", depth, 100);
		if (Button("更新深度", 125))
		{
			command = delegate
			{
				EditAffix(null, add: false);
			};
		}
		if (selectedAffix != null && Button("加入「" + selectedAffix.Name + "」", 0, emphasis: true))
		{
			command = delegate
			{
				EditAffix(selectedAffix.Id, add: true);
			};
		}
		GUILayout.EndHorizontal();
		GUILayout.Label("可自由加裝詞條。部分效果仍需要對應的武器類型、彈匣或攻擊動作。", muted);
		GUILayout.EndVertical();
		Pick("詞條名稱或 ID", catalog.Affixes, (Choice row) => object.ReferenceEquals(selectedAffix, row), delegate(Choice row)
		{
			selectedAffix = row;
		});
	}

	private IEnumerable<object> Weapons(object player)
	{
		return from instance in Game.Each(Game.Read(player, "equipment")).Concat(Game.Each(Game.Read(player, "inventory"))).Distinct()
			where Game.Text(getItem.Invoke(null, new object[1] { Game.Id(instance) }), "slot") == "Weapon"
			select instance;
	}

	private void EditAffix(string id, bool add)
	{
		if (!Weapons(RequirePlayer()).Contains(equippedTarget))
		{
			throw new InvalidOperationException("所選武器已經不在你的背包或裝備欄。");
		}
		List<string> list = Ids(Game.Text(equippedTarget, "affixes"));
		int num = ReadInt(depth, "生成深度", 0, 9999);
		if (id != null && add && !list.Contains(id))
		{
			list.Add(id);
		}
		if (id != null && !add)
		{
			list.RemoveAll((string value) => value == id);
		}
		Game.Write(equippedTarget, "affixes", string.Join(",", list.ToArray()));
		Game.Write(equippedTarget, "affixAt", num);
		RefreshGame();
		Report("已更新武器詞條。");
	}

	private static List<string> Ids(string value)
	{
		return (from id in value.Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries)
			select id.Trim()).Distinct().ToList();
	}

	private void DrawTravel()
	{
		GUILayout.BeginVertical(card);
		GUILayout.Label("冒險排程", heading);
		DrawQueued("下一個事件", nextEvent, delegate
		{
			nextEvent = null;
			replaceNextEncounter = false;
		});
		DrawQueued("下一步目的樓層", nextFloor, delegate
		{
			nextFloor = null;
		});
		DrawDepth();
		GUILayout.Label("走完一步後在探索交界換樓。事件會在回到探索時接上，當前事件與戰鬥會照常走完。", muted);
		GUILayout.BeginHorizontal();
		if (Button("選擇事件", 150, travelTab == 0) && travelTab != 0)
		{
			travelTab = 0;
			target = null;
		}
		if (Button("選擇樓層", 150, travelTab == 1) && travelTab != 1)
		{
			travelTab = 1;
			target = null;
		}
		if (Button("本角色專屬事件", 174, travelTab == 2) && travelTab != 2)
		{
			travelTab = 2;
			target = null;
			command = delegate
			{
				RefreshCatalog(force: false);
			};
		}
		if (Button("重新整理清單", 160))
		{
			command = delegate
			{
				RefreshCatalog(force: true);
			};
		}
		GUILayout.EndHorizontal();
		if (target != null)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(target.Label, label);
			if (Button("加入排程", 145, emphasis: true))
			{
				command = delegate
				{
					RequirePlayer();
					if (travelTab == 1)
					{
						nextFloor = target;
						floorAfter = Game.Number(runServer, "nodesCleared");
					}
					else
					{
						nextEvent = target;
						replaceNextEncounter = Game.Text(runServer, "phase") == "Explore";
					}
					Report("已排程 " + target.Label + "。");
				};
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndVertical();
		if (travelTab == 2)
		{
			Pick("專屬事件或物品名稱", catalog.RoleEvents, (Choice row) => object.ReferenceEquals(target, row), delegate(Choice row)
			{
				target = row;
			});
		}
		else
		{
			Pick((travelTab == 0) ? "事件標題或 ID" : "樓層名稱或 ID", (travelTab == 0) ? catalog.Events : catalog.Floors, (Choice row) => object.ReferenceEquals(target, row), delegate(Choice row)
			{
				target = row;
			});
		}
	}

	private void DrawQueued(string text, Choice value, Action cancel)
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(text + "\u3000" + ((value == null) ? "未排程" : value.Label), label);
		if (value != null && Button("取消", 94))
		{
			command = cancel;
		}
		GUILayout.EndHorizontal();
	}

	private void Pick(string key, Choice[] data, Func<Choice, bool> selected, Action<Choice> choose)
	{
		GUILayout.BeginVertical(card);
		query.TryGetValue(key, out var value);
		pages.TryGetValue(key, out var value2);
		GUILayout.BeginHorizontal();
		string text = Field(key, value ?? "", 0);
		if (Button("清空", 78))
		{
			text = "";
		}
		GUILayout.EndHorizontal();
		if (text != (value ?? ""))
		{
			query[key] = text;
			value2 = 0;
		}
		string[] terms = text.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		Choice[] array = ((terms.Length == 0) ? data : data.Where((Choice row) => terms.All((string term) => row.Label.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 || row.SearchExtra.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray());
		int num = Math.Max(1, (array.Length + 12 - 1) / 12);
		value2 = Mathf.Clamp(value2, 0, num - 1);
		foreach (Choice item in array.Skip(value2 * 12).Take(12))
		{
			if (Button(item.Label, 0, selected(item)))
			{
				choose(item);
			}
		}
		GUILayout.BeginHorizontal();
		if (value2 > 0 && Button("上一頁", 94))
		{
			value2--;
		}
		GUILayout.Label(array.Length + " 筆\u3000" + (value2 + 1) + " / " + num, muted);
		if (value2 + 1 < num && Button("下一頁", 94))
		{
			value2++;
		}
		pages[key] = value2;
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	private static int ReadInt(string value, string name, int low, int high)
	{
		if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) || result < low || result > high)
		{
			throw new FormatException(name + "請輸入 " + low + " 到 " + high + " 間的整數。");
		}
		return result;
	}

	private void DrawGrid(string[] labels, string[] values, int start)
	{
		for (int i = 0; i < labels.Length; i += 3)
		{
			GUILayout.BeginHorizontal();
			for (int j = i; j < Math.Min(i + 3, labels.Length); j++)
			{
				values[start + j] = Field(labels[j], values[start + j], 0);
			}
			GUILayout.EndHorizontal();
		}
	}

	private string Field(string caption, string text, int width)
	{
		GUILayout.BeginHorizontal((width > 0) ? GUILayout.Width(width + 125) : GUILayout.ExpandWidth(expand: true));
		GUILayout.Label(caption, label, GUILayout.Width(112f));
		string result = GUILayout.TextField(text ?? "", input, (width > 0) ? GUILayout.Width(width) : GUILayout.ExpandWidth(expand: true));
		GUILayout.EndHorizontal();
		return result;
	}

	private bool Button(string text, int width = 0, bool emphasis = false)
	{
		return GUILayout.Button(text, emphasis ? primary : button, (width > 0) ? GUILayout.Width(width) : GUILayout.ExpandWidth(expand: true));
	}

	private Texture2D Paint(float red, float green, float blue, float alpha = 1f)
	{
		Texture2D texture2D = new Texture2D(1, 1);
		texture2D.SetPixel(0, 0, new Color(red, green, blue, alpha));
		texture2D.Apply();
		uiTextures.Add(texture2D);
		return texture2D;
	}

	private GUIStyle TextStyle(int size, Color color, bool bold = false)
	{
		GUIStyle gUIStyle = new GUIStyle(GUI.skin.label);
		gUIStyle.font = font;
		gUIStyle.fontSize = size;
		gUIStyle.wordWrap = true;
		gUIStyle.fontStyle = (bold ? FontStyle.Bold : FontStyle.Normal);
		GUIStyle gUIStyle2 = gUIStyle;
		gUIStyle2.normal.textColor = color;
		return gUIStyle2;
	}

	private void CreateStyles()
	{
		font = Font.CreateDynamicFontFromOSFont(new string[2] { "Microsoft JhengHei", "Segoe UI" }, 18);
		Color color = new Color(0.91f, 0.94f, 0.97f);
		Color color2 = new Color(0.54f, 0.94f, 0.86f);
		label = TextStyle(16, color);
		muted = TextStyle(15, new Color(0.65f, 0.76f, 0.82f));
		title = TextStyle(30, color, bold: true);
		heading = TextStyle(20, color2, bold: true);
		shell = new GUIStyle
		{
			padding = new RectOffset(18, 18, 13, 9)
		};
		shell.normal.background = Paint(0.045f, 0.09f, 0.115f, 0.97f);
		card = new GUIStyle
		{
			padding = new RectOffset(11, 11, 8, 8),
			margin = new RectOffset(0, 5, 0, 8)
		};
		card.normal.background = Paint(0.08f, 0.15f, 0.19f);
		button = new GUIStyle(GUI.skin.button)
		{
			font = font,
			fontSize = 16,
			alignment = TextAnchor.MiddleLeft,
			padding = new RectOffset(10, 10, 5, 5),
			fixedHeight = 33f,
			margin = new RectOffset(3, 3, 3, 3)
		};
		button.normal.background = Paint(0.13f, 0.23f, 0.29f);
		button.hover.background = Paint(0.2f, 0.35f, 0.4f);
		button.active.background = Paint(0.11f, 0.37f, 0.34f);
		GUIStyleState normal = button.normal;
		GUIStyleState hover = button.hover;
		Color color4 = (button.active.textColor = color);
		Color textColor = (hover.textColor = color4);
		normal.textColor = textColor;
		primary = new GUIStyle(button)
		{
			fontStyle = FontStyle.Bold
		};
		primary.normal.background = Paint(0.12f, 0.35f, 0.32f);
		primary.normal.textColor = color2;
		input = new GUIStyle(GUI.skin.textField)
		{
			font = font,
			fontSize = 16,
			fixedHeight = 32f,
			padding = new RectOffset(8, 8, 4, 4)
		};
		input.normal.background = Paint(0.055f, 0.105f, 0.14f);
		input.focused.background = Paint(0.095f, 0.235f, 0.24f);
		GUIStyleState normal2 = input.normal;
		GUIStyleState focused = input.focused;
		Color color7 = (input.hover.textColor = color);
		Color textColor2 = (focused.textColor = color7);
		normal2.textColor = textColor2;
	}

	private void BindCriticalRolls(Type server, Type player)
	{
		harmony.Patch(Game.Method(server, "AttackRoll", player), null, Hook("ForceAttackRoll"));
		harmony.Patch(Game.Method(server, "CritRoll", player, typeof(int)), null, Hook("ForceCrit"));
		harmony.Patch(Game.Method(server, "DdCrit", player, typeof(int)), null, Hook("ForceCrit"));
		MethodInfo methodInfo = Game.Method(server, "Check", player, Game.TypeOf("Attr"), typeof(int), typeof(int));
		MethodInfo method = typeof(Workshop).GetMethod("ForceCheckResult", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(methodInfo.ReturnType);
		harmony.Patch(methodInfo, null, new HarmonyMethod(method), Hook("ForceCheckDie"));
	}

	private static bool ForcesCritical(object player)
	{
		if (active != null && active.forceCritical && player != null && object.ReferenceEquals(active.runPlayer, player))
		{
			return object.ReferenceEquals(active.Player(), player);
		}
		return false;
	}

	private static void ForceAttackRoll(object __0, ref int __result)
	{
		if (ForcesCritical(__0))
		{
			__result = 20;
		}
	}

	private static void ForceCrit(object __0, ref bool __result)
	{
		if (ForcesCritical(__0))
		{
			__result = true;
		}
	}

	private static int CheckDie(System.Random rng, int min, int max, object player)
	{
		if (!ForcesCritical(player))
		{
			return rng.Next(min, max);
		}
		return 20;
	}

	private static IEnumerable<CodeInstruction> ForceCheckDie(IEnumerable<CodeInstruction> instructions)
	{
		MethodInfo next = typeof(System.Random).GetMethod("Next", new Type[2]
		{
			typeof(int),
			typeof(int)
		});
		MethodInfo replacement = typeof(Workshop).GetMethod("CheckDie", BindingFlags.Static | BindingFlags.NonPublic);
		List<CodeInstruction> code = new List<CodeInstruction>(instructions);
		int matches = 0;
		for (int i = 0; i < code.Count; i++)
		{
			CodeInstruction instruction = code[i];
			if (i >= 2 && instruction.Calls(next) && code[i - 2].opcode == OpCodes.Ldc_I4_1 && code[i - 1].opcode == OpCodes.Ldc_I4_S && Convert.ToInt32(code[i - 1].operand) == 21)
			{
				CodeInstruction player = new CodeInstruction(OpCodes.Ldarg_1);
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
		if (matches == 0)
		{
			throw new InvalidOperationException("找不到屬性檢定 d20 擲骰位置。");
		}
	}

	private static void ForceCheckResult<T>(object __0, ref T __result)
	{
		if (ForcesCritical(__0))
		{
			object obj = __result;
			if (obj != null && !Game.Yes(obj, "critical"))
			{
				int num = Game.Number(obj, "roll");
				Game.Write(obj, "roll", 20);
				Game.Write(obj, "total", Game.Number(obj, "total") - num + 20);
				Game.Write(obj, "critical", true);
				Game.Write(obj, "success", true);
				Game.Write(obj, "fumble", false);
				Game.Write(obj, "text", Game.Text(obj, "text") + "（開發者模式：大成功）");
				__result = (T)obj;
			}
		}
	}
}
