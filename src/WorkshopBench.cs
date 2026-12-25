using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BackroomsWorkshop
{
    public sealed partial class Workshop
    {
        private static readonly string[] benchTabs = { "物品底材", "數值與效果", "技能", "詞條" };
        private static readonly string[] commonFields =
        {
            "slot", "damage", "damageTwoHanded", "damageType", "weaponType", "handedness", "attackAttr",
            "accuracy", "durability", "armor", "initiative", "maxHp", "maxSanity", "capacity", "sanityGuard",
            "heal", "calm", "food", "water", "magazine", "ammo", "addTrait"
        };
        private static readonly string[] commonLabels =
        {
            "裝備部位", "傷害骰", "雙手傷害骰", "傷害類型", "武器類型", "握持方式", "攻擊屬性",
            "命中加成", "耐久", "護甲", "先攻", "生命上限", "理智上限", "背包容量", "理智減傷",
            "回血", "恢復理智", "飽食", "飲水", "彈匣容量", "彈藥 ID", "附加特質 ID"
        };
        private string fieldFilter = "";

        private void DrawBench()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("自訂物品", heading);
            GUILayout.Label("選一件遊戲物品當底材，再指定數值、技能與詞條。工作檯沒有製作點數或技能名額。", muted);
            if (template != null)
            {
                GUILayout.BeginHorizontal();
                buildName = Field("自訂名稱", buildName, 0);
                GUILayout.Label(template.Label, muted, GUILayout.Width(320));
                GUILayout.EndHorizontal();
                buildDescription = Field("物品說明", buildDescription, 0);
            }
            GUILayout.BeginHorizontal();
            for (int i = 0; i < benchTabs.Length; i++)
                if (Button(benchTabs[i], 130, benchTab == i)) benchTab = i;
            GUILayout.FlexibleSpace();
            if (template != null && Button(Player() == null ? "排入開局背包" : "製作並放入背包", 184, true))
                command = QueuePreset;
            GUILayout.EndHorizontal();
            if (workOrders.Count > 0)
            {
                GUILayout.Label("待交付 " + workOrders.Count + " 件　下一件 " + Game.Text(workOrders.Peek().Definition, "name"), label);
                if (Button("清除待交付裝備", 180))
                    command = () => { workOrders.Clear(); Report("已清除待交付裝備。"); };
            }
            GUILayout.EndVertical();
            if (benchTab == 0 || template == null)
                Pick("底材名稱或 ID", catalog.Items, row => ReferenceEquals(template, row), SelectTemplate);
            else if (benchTab == 1) DrawGearFields();
            else if (benchTab == 2) Pick("技能名稱或 ID", catalog.Skills, row => buildSkills.Contains(row.Id), row => Toggle(buildSkills, row.Id));
            else Pick("自訂詞條名稱或 ID", catalog.Affixes, row => buildAffixes.Contains(row.Id), row => Toggle(buildAffixes, row.Id));
        }

        private static void Toggle(System.Collections.Generic.HashSet<string> set, string id)
        {
            if (!set.Add(id)) set.Remove(id);
        }

        private void SelectTemplate(Choice row)
        {
            if (ReferenceEquals(template, row)) return;
            template = row;
            buildName = row.Name + "（自訂）";
            buildDescription = Game.Text(row.Value, "description");
            buildFields.Clear();
            foreach (var field in EditableFields())
                buildFields.Add(field.Name, DisplayValue(field.GetValue(row.Value)));
            buildFields["personal"] = "否";
            buildFields["locked"] = "否";
            buildFields["cgOwner"] = "";
            buildFields["worksFor"] = "";
            buildFields["sharedWith"] = "";
            var bonus = Game.Read(row.Value, "attrBonus") as int[];
            for (int i = 0; i < gearAttributes.Length; i++)
                gearAttributes[i] = (bonus != null && i < bonus.Length ? bonus[i] : 0).ToString(CultureInfo.InvariantCulture);
            buildAffixes.Clear();
            buildSkills.Clear();
            var skills = Game.Read(row.Value, "skills") as string[];
            if (skills != null) buildSkills.UnionWith(skills.Where(skill => !string.IsNullOrEmpty(skill)));
            benchTab = 1;
        }

        private static FieldInfo[] EditableFields()
        {
            return Game.TypeOf("ItemDef").GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(field => !field.IsInitOnly && field.Name != "id" && field.Name != "name" &&
                    field.Name != "description" && field.Name != "skills" && field.Name != "attrBonus" &&
                    (field.FieldType.IsEnum || field.FieldType == typeof(int) || field.FieldType == typeof(float) ||
                     field.FieldType == typeof(string) || field.FieldType == typeof(string[]) || field.FieldType == typeof(bool)))
                .OrderBy(field => Array.IndexOf(commonFields, field.Name) < 0 ? int.MaxValue : Array.IndexOf(commonFields, field.Name))
                .ThenBy(field => field.Name).ToArray();
        }

        private void DrawGearFields()
        {
            GUILayout.BeginVertical(card);
            GUILayout.Label("裝備屬性加成", heading);
            DrawGrid(attributes, gearAttributes, 0);
            GUILayout.Label("物品欄位", heading);
            fieldFilter = Field("篩選欄位", fieldFilter, 0);
            foreach (var field in EditableFields())
            {
                int index = Array.IndexOf(commonFields, field.Name);
                string caption = index < 0 ? field.Name : commonLabels[index];
                if ((caption + " " + field.Name).IndexOf(fieldFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(caption, label, GUILayout.Width(180));
                Type type = field.FieldType;
                string current = buildFields[field.Name];
                if (type == typeof(bool) || type.IsEnum)
                {
                    string[] options = type.IsEnum ? Enum.GetNames(type) : new[] { "否", "是" };
                    if (Button(current + "  ›", 220))
                        buildFields[field.Name] = options[(Array.IndexOf(options, current) + 1) % options.Length];
                    GUILayout.FlexibleSpace();
                }
                else buildFields[field.Name] = GUILayout.TextField(current, input, GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        private void QueuePreset()
        {
            if (game == null || !Game.Guest(game) || template == null)
                throw new InvalidOperationException("請在離線單人模式選擇物品底材。");
            if (string.IsNullOrWhiteSpace(buildName)) throw new FormatException("請填寫物品名稱。");
            var definition = Activator.CreateInstance(Game.TypeOf("ItemDef"), true);
            foreach (var field in EditableFields())
                field.SetValue(definition, Parse(field, buildFields[field.Name], field.GetValue(template.Value)));
            var additions = gearAttributes.Select((value, index) => ReadInt(value, attributes[index], -99999, 99999)).ToArray();
            Game.Write(definition, "attrBonus", additions);
            Game.Write(definition, "id", "workshop_" + Guid.NewGuid().ToString("N"));
            Game.Write(definition, "name", buildName.Trim());
            Game.Write(definition, "description", buildDescription);
            Game.Write(definition, "skills", buildSkills.ToArray());
            workOrders.Enqueue(new Preset(definition, string.Join(",", buildAffixes.ToArray())));
            nextGrantTime = 0;
            Report("已排入背包交付 · " + buildName.Trim());
        }

        private static string DisplayValue(object value)
        {
            if (value is bool) return (bool)value ? "是" : "否";
            if (value is string[]) return string.Join(", ", (string[])value);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static object Parse(FieldInfo field, string value, object original)
        {
            if (value == DisplayValue(original)) return original is Array ? ((Array)original).Clone() : original;
            var type = field.FieldType;
            if (type == typeof(string)) return value.Trim();
            if (type == typeof(string[])) return Ids(value).ToArray();
            if (type == typeof(bool)) return value == "是";
            if (type.IsEnum) return Enum.Parse(type, value);
            if (type == typeof(int)) return ReadInt(value, field.Name, -99999, 99999);
            float number;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
                float.IsNaN(number) || Math.Abs(number) > 99999f)
                throw new FormatException(field.Name + "請輸入 -99999 到 99999 間的數字。");
            return number;
        }
    }
}
