using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace BackroomsWorkshop
{
    public sealed partial class Workshop
    {
        private static readonly string[] tabs = { "角色狀態", "物品生成", "武器詞條", "事件與樓層", "裝備工作檯", "任務", "戰鬥測試" };
        private static readonly string[] attributes = { "力量", "敏捷", "體質", "感知", "智力", "魅力" };
        private static readonly string[] playerFields = { "hp", "sanity", "coins", "hunger", "thirst", "inventoryBase", "level" };
        private static readonly string[] playerLabels = { "生命", "理智", "金錢", "飢餓", "口渴", "背包基礎容量", "角色等級" };
        private readonly Dictionary<string, string> query = new Dictionary<string, string>();
        private readonly Dictionary<string, int> pages = new Dictionary<string, int>();
        private readonly List<Texture2D> uiTextures = new List<Texture2D>();
        private readonly HashSet<string> buildSkills = new HashSet<string>();
        private readonly HashSet<string> buildAffixes = new HashSet<string>();
        private readonly Dictionary<string, string> buildFields = new Dictionary<string, string>();
        private Font font;
        private GUIStyle shell, card, button, primary, label, muted, title, heading, input;
        private int tab, travelTab, benchTab;
        private Vector2 scroll;
        private object draftPlayer, equippedTarget;
        private string[] playerDraft;
        private Choice spawn, selectedAffix, target, template;
        private string quantity = "1", depth = "0", buildName = "", buildDescription = "";
        private string[] gearAttributes = new string[6];

        private void OnGUI()
        {
            if (!opened) return;
            if (font == null) CreateStyles();
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1040f, Screen.height / 680f), .45f, 1.45f);
            var oldMatrix = GUI.matrix;
            int oldDepth = GUI.depth;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            GUI.depth = -100;
            float width = Mathf.Min(1240, Screen.width / scale - 28);
            float height = Screen.height / scale - 32;
            GUI.DrawTexture(new Rect(0, 0, Screen.width / scale, Screen.height / scale), shell.normal.background);
            GUILayout.BeginArea(new Rect((Screen.width / scale - width) / 2, 16, width, height), shell);
            GUILayout.BeginHorizontal();
            GUILayout.Label("後室創造工作檯", title);
            GUILayout.FlexibleSpace();
            GUILayout.Label(Player() != null ? "離線單人冒險" : "離線單人 · 開局準備", muted, GUILayout.Width(145), GUILayout.Height(36));
            if (Button("關閉  F9", 104)) SetOpen(false);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < tabs.Length; i++)
                if (Button(tabs[i], 0, tab == i)) { tab = i; scroll = Vector2.zero; }
            GUILayout.EndHorizontal();
            GUILayout.Space(10);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            if (tab == 6)
            {
                if (Player() != null) DrawCombatTest();
                else GUILayout.Label("開始單人冒險後即可使用這一頁。", label);
            }
            else if (catalog == null)
            {
                if (Button("重新讀取遊戲資料", 180)) command = () => RefreshCatalog(true);
            }
            else if (tab == 4) DrawBench();
            else
            {
                var player = Player();
                if (player == null)
                {
                    var lobby = LobbyPlayer();
                    if (tab == 0 && lobby != null) DrawStartingCharacters();
                    else GUILayout.Label("開始單人冒險後即可使用這一頁。", label);
                }
                else if (tab == 0) DrawPlayer(player);
                else if (tab == 1) DrawSpawn();
                else if (tab == 2) DrawAffix(player);
                else if (tab == 3) DrawTravel();
                else DrawQuests();
            }
            GUILayout.EndScrollView();
            GUILayout.Label(notice ?? "F9 可隨時開關。開局前可先準備自訂裝備。", muted, GUILayout.MinHeight(26));
            GUILayout.EndArea();
            GUI.matrix = oldMatrix;
            GUI.depth = oldDepth;
        }

        private void DrawPlayer(object player)
        {
            GUILayout.BeginHorizontal();
            if (Button("數值", 130, playerTab == 0)) playerTab = 0;
            if (Button("增益與異常", 145, playerTab == 1)) playerTab = 1;
            if (Button("切換角色", 130, playerTab == 2)) playerTab = 2;
            GUILayout.EndHorizontal();
            if (playerTab == 1) { DrawConditions(player); return; }
            if (playerTab == 2) { DrawCharacters(player); return; }
            if (!ReferenceEquals(draftPlayer, player)) ReadPlayerDraft(player);
            GUILayout.BeginVertical(card);
            GUILayout.BeginHorizontal();
            GUILayout.Label("生存狀態", heading);
            GUILayout.FlexibleSpace();
            if (Button(invincible ? "無敵  開啟中" : "開啟無敵", 145, invincible))
                command = () => { RequirePlayer(); invincible = !invincible; Report(invincible ? "無敵已開啟。" : "無敵已關閉。"); };
            if (Button(forceCritical ? "擲骰大成功  開啟中" : "擲骰必定大成功", 175, forceCritical))
                command = () =>
                {
                    RequirePlayer();
                    forceCritical = !forceCritical;
                    Report(forceCritical ? "角色擲骰大成功已開啟。" : "角色擲骰大成功已關閉。");
                };
            if (Button("回滿生命與理智", 165))
                command = () =>
                {
                    var own = RequirePlayer();
                    Game.Write(own, "hp", Game.Number(own, "MaxHpNow"));
                    Game.Write(own, "sanity", Game.Number(own, "MaxSanityNow"));
                    ReadPlayerDraft(own);
                    RefreshGame();
                    Report("已回滿生命與理智。");
                };
            GUILayout.EndHorizontal();
            GUILayout.Label("目前生命 " + Game.Number(player, "hp") + " / " + Game.Number(player, "MaxHpNow") +
                "    理智 " + Game.Number(player, "sanity") + " / " + Game.Number(player, "MaxSanityNow"), muted);
            DrawGrid(playerLabels, playerDraft, attributes.Length);
            GUILayout.EndVertical();
            GUILayout.BeginVertical(card);
            GUILayout.Label("六項基礎屬性", heading);
            DrawGrid(attributes, playerDraft, 0);
            GUILayout.BeginHorizontal();
            if (Button("讀取目前數值", 152)) command = () => ReadPlayerDraft(RequirePlayer());
            if (Button("套用全部變更", 152, true)) command = ApplyPlayer;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private void ReadPlayerDraft(object player)
        {
            int[] current = (int[])Game.Read(player, "attributes");
            playerDraft = current.Take(attributes.Length).Concat(playerFields.Select(name => Game.Number(player, name)))
                .Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
            draftPlayer = player;
        }

        private void ApplyPlayer()
        {
            var player = RequirePlayer();
            var attrs = (int[])((int[])Game.Read(player, "attributes")).Clone();
            var values = playerDraft.Select((value, index) => ReadInt(value, index < attributes.Length
                ? attributes[index] : playerLabels[index - attributes.Length],
                index == attributes.Length + playerFields.Length - 1 ? 1 : 0, 99999)).ToArray();
            for (int i = 0; i < attributes.Length; i++) attrs[i] = values[i];
            Game.Write(player, "attributes", attrs);
            int level = values[attributes.Length + playerFields.Length - 1];
            if (level != Game.Number(player, "level"))
            {
                Game.Write(player, "level", level);
                int threshold = (int)xpToNext.Invoke(null, new object[] { level });
                Game.Write(player, "xp", Math.Min(Game.Number(player, "xp"), threshold - 1));
            }
            syncStats.Invoke(runServer, new[] { player });
            for (int i = 0; i < playerFields.Length - 1; i++)
            {
                int value = values[i + attributes.Length];
                if (i == 0) value = Math.Min(value, Game.Number(player, "MaxHpNow"));
                if (i == 1) value = Math.Min(value, Game.Number(player, "MaxSanityNow"));
                Game.Write(player, playerFields[i], value);
            }
            ReadPlayerDraft(player);
            RefreshGame();
            Report("已套用角色數值。無敵開啟時會保護生命和理智。");
        }

        private void DrawSpawn()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("新增到背包", heading);
            GUILayout.Label(spawn == null ? "從下方選擇物品" : spawn.Label, label);
            if (spawn != null)
            {
                GUILayout.Label(Game.Text(spawn.Value, "description"), muted);
                GUILayout.BeginHorizontal();
                quantity = Field("數量", quantity, 80);
                if (Button("加入背包", 154, true))
                    command = () =>
                    {
                        var player = RequirePlayer();
                        int requested = ReadInt(quantity, "數量", 1, 999);
                        int added = 0;
                        try
                        {
                            while (added < requested && Give(player, spawn.Value, null)) added++;
                        }
                        finally
                        {
                            if (added > 0) RefreshGame();
                        }
                        Report("已加入 " + added + " / " + requested + " 個「" + spawn.Name + "」。" +
                            (added < requested ? " 背包沒有足夠空間。" : ""));
                    };
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            Pick("物品名稱或 ID", catalog.Items, row => ReferenceEquals(spawn, row), row => spawn = row);
        }

        private void DrawAffix(object player)
        {
            var weapons = Weapons(player).ToArray();
            if (!weapons.Contains(equippedTarget)) equippedTarget = null;
            GUILayout.BeginVertical(card);
            GUILayout.Label("背包與已裝備武器", heading);
            if (weapons.Length == 0) GUILayout.Label("目前沒有武器。可在物品生成頁加入一把。", muted);
            for (int i = 0; i < weapons.Length; i++)
            {
                var instance = weapons[i];
                var definition = getItem.Invoke(null, new object[] { Game.Id(instance) });
                if (Button((i + 1) + "  " + Game.Text(definition, "name") + "  [" + Game.Id(instance) + "]",
                    0, ReferenceEquals(instance, equippedTarget)))
                {
                    equippedTarget = instance;
                    depth = Game.Text(instance, "affixAt");
                }
            }
            GUILayout.EndVertical();
            if (equippedTarget == null) return;
            var existing = Ids(Game.Text(equippedTarget, "affixes"));
            GUILayout.BeginVertical(card);
            GUILayout.Label("目前詞條", heading);
            if (existing.Count == 0) GUILayout.Label("這把武器沒有詞條。", muted);
            foreach (string id in existing)
            {
                var def = catalog.Affixes.FirstOrDefault(row => row.Id == id);
                GUILayout.BeginHorizontal();
                GUILayout.Label(def == null ? id : def.Label, label);
                if (Button("移除", 94)) command = () => EditAffix(id, false);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            depth = Field("生成深度", depth, 100);
            if (Button("更新深度", 125)) command = () => EditAffix(null, false);
            if (selectedAffix != null && Button("加入「" + selectedAffix.Name + "」", 0, true))
                command = () => EditAffix(selectedAffix.Id, true);
            GUILayout.EndHorizontal();
            GUILayout.Label("可自由加裝詞條。部分效果仍需要對應的武器類型、彈匣或攻擊動作。", muted);
            GUILayout.EndVertical();
            Pick("詞條名稱或 ID", catalog.Affixes, row => ReferenceEquals(selectedAffix, row), row => selectedAffix = row);
        }

        private IEnumerable<object> Weapons(object player)
        {
            return Game.Each(Game.Read(player, "equipment")).Concat(Game.Each(Game.Read(player, "inventory"))).Distinct()
                .Where(instance => Game.Text(getItem.Invoke(null, new object[] { Game.Id(instance) }), "slot") == "Weapon");
        }

        private void EditAffix(string id, bool add)
        {
            if (!Weapons(RequirePlayer()).Contains(equippedTarget))
                throw new InvalidOperationException("所選武器已經不在你的背包或裝備欄。");
            var ids = Ids(Game.Text(equippedTarget, "affixes"));
            int at = ReadInt(depth, "生成深度", 0, 9999);
            if (id != null && add && !ids.Contains(id)) ids.Add(id);
            if (id != null && !add) ids.RemoveAll(value => value == id);
            Game.Write(equippedTarget, "affixes", string.Join(",", ids.ToArray()));
            Game.Write(equippedTarget, "affixAt", at);
            RefreshGame();
            Report("已更新武器詞條。");
        }

        private static List<string> Ids(string value)
        {
            return value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()).Distinct().ToList();
        }

        private void DrawTravel()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("冒險排程", heading);
            DrawQueued("下一個事件", nextEvent, () => { nextEvent = null; replaceNextEncounter = false; });
            DrawQueued("下一步目的樓層", nextFloor, () => nextFloor = null);
            DrawDepth();
            GUILayout.Label("走完一步後在探索交界換樓。事件會在回到探索時接上，當前事件與戰鬥會照常走完。", muted);
            GUILayout.BeginHorizontal();
            if (Button("選擇事件", 150, travelTab == 0) && travelTab != 0) { travelTab = 0; target = null; }
            if (Button("選擇樓層", 150, travelTab == 1) && travelTab != 1) { travelTab = 1; target = null; }
            if (Button("本角色專屬事件", 174, travelTab == 2) && travelTab != 2)
            {
                travelTab = 2;
                target = null;
                command = () => RefreshCatalog(false);
            }
            if (Button("重新整理清單", 160)) command = () => RefreshCatalog(true);
            GUILayout.EndHorizontal();
            if (target != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(target.Label, label);
                if (Button("加入排程", 145, true))
                    command = () =>
                    {
                        RequirePlayer();
                        if (travelTab == 1) { nextFloor = target; floorAfter = Game.Number(runServer, "nodesCleared"); }
                        else { nextEvent = target; replaceNextEncounter = Game.Text(runServer, "phase") == "Explore"; }
                        Report("已排程 " + target.Label + "。");
                    };
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            if (travelTab == 2)
                Pick("專屬事件或物品名稱", catalog.RoleEvents, row => ReferenceEquals(target, row), row => target = row);
            else Pick(travelTab == 0 ? "事件標題或 ID" : "樓層名稱或 ID",
                travelTab == 0 ? catalog.Events : catalog.Floors, row => ReferenceEquals(target, row), row => target = row);
        }

        private void DrawQueued(string text, Choice value, Action cancel)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(text + "　" + (value == null ? "未排程" : value.Label), label);
            if (value != null && Button("取消", 94)) command = cancel;
            GUILayout.EndHorizontal();
        }

        private void Pick(string key, Choice[] data, Func<Choice, bool> selected, Action<Choice> choose)
        {
            GUILayout.BeginVertical(card);
            string filter;
            query.TryGetValue(key, out filter);
            int page;
            pages.TryGetValue(key, out page);
            GUILayout.BeginHorizontal();
            string value = Field(key, filter ?? "", 0);
            if (Button("清空", 78)) value = "";
            GUILayout.EndHorizontal();
            if (value != (filter ?? "")) { query[key] = value; page = 0; }
            string[] terms = value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var filtered = terms.Length == 0 ? data : data.Where(row =>
                terms.All(term => row.Label.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    row.SearchExtra.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            const int size = 12;
            int count = Math.Max(1, (filtered.Length + size - 1) / size);
            page = Mathf.Clamp(page, 0, count - 1);
            foreach (var row in filtered.Skip(page * size).Take(size))
                if (Button(row.Label, 0, selected(row))) choose(row);
            GUILayout.BeginHorizontal();
            if (page > 0 && Button("上一頁", 94)) page--;
            GUILayout.Label(filtered.Length + " 筆　" + (page + 1) + " / " + count, muted);
            if (page + 1 < count && Button("下一頁", 94)) page++;
            pages[key] = page;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private static int ReadInt(string value, string name, int low, int high)
        {
            int number;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ||
                number < low || number > high)
                throw new FormatException(name + "請輸入 " + low + " 到 " + high + " 間的整數。");
            return number;
        }

        private void DrawGrid(string[] labels, string[] values, int start)
        {
            for (int i = 0; i < labels.Length; i += 3)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Math.Min(i + 3, labels.Length); j++)
                    values[start + j] = Field(labels[j], values[start + j], 0);
                GUILayout.EndHorizontal();
            }
        }

        private string Field(string caption, string text, int width)
        {
            GUILayout.BeginHorizontal(width > 0 ? GUILayout.Width(width + 125) : GUILayout.ExpandWidth(true));
            GUILayout.Label(caption, label, GUILayout.Width(112));
            string value = GUILayout.TextField(text ?? "", input, width > 0 ? GUILayout.Width(width) : GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            return value;
        }

        private bool Button(string text, int width = 0, bool emphasis = false)
        {
            return GUILayout.Button(text, emphasis ? primary : button, width > 0 ? GUILayout.Width(width) : GUILayout.ExpandWidth(true));
        }

        private Texture2D Paint(float red, float green, float blue, float alpha = 1)
        {
            var texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, new Color(red, green, blue, alpha));
            texture.Apply();
            uiTextures.Add(texture);
            return texture;
        }

        private GUIStyle TextStyle(int size, Color color, bool bold = false)
        {
            var style = new GUIStyle(GUI.skin.label) { font = font, fontSize = size, wordWrap = true,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal };
            style.normal.textColor = color;
            return style;
        }

        private void CreateStyles()
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Segoe UI" }, 18);
            var ink = new Color(.91f, .94f, .97f);
            var accent = new Color(.54f, .94f, .86f);
            label = TextStyle(16, ink);
            muted = TextStyle(15, new Color(.65f, .76f, .82f));
            title = TextStyle(30, ink, true);
            heading = TextStyle(20, accent, true);
            shell = new GUIStyle { padding = new RectOffset(18, 18, 13, 9) };
            shell.normal.background = Paint(.045f, .09f, .115f, .97f);
            card = new GUIStyle { padding = new RectOffset(11, 11, 8, 8), margin = new RectOffset(0, 5, 0, 8) };
            card.normal.background = Paint(.08f, .15f, .19f);
            button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(10, 10, 5, 5), fixedHeight = 33, margin = new RectOffset(3, 3, 3, 3) };
            button.normal.background = Paint(.13f, .23f, .29f);
            button.hover.background = Paint(.20f, .35f, .40f);
            button.active.background = Paint(.11f, .37f, .34f);
            button.normal.textColor = button.hover.textColor = button.active.textColor = ink;
            primary = new GUIStyle(button) { fontStyle = FontStyle.Bold };
            primary.normal.background = Paint(.12f, .35f, .32f);
            primary.normal.textColor = accent;
            input = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 16, fixedHeight = 32,
                padding = new RectOffset(8, 8, 4, 4) };
            input.normal.background = Paint(.055f, .105f, .14f);
            input.focused.background = Paint(.095f, .235f, .24f);
            input.normal.textColor = input.focused.textColor = input.hover.textColor = ink;
        }
    }
}
