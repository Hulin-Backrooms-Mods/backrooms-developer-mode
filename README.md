# Backrooms Developer Mode

**開發者模式模組** · v0.2.9

在單人遊戲中調整角色、物品與探索流程的開發者工具。

[下載最新版](https://github.com/Hulin-Backrooms-Mods/backrooms-developer-mode/releases/latest)

## 功能

- F9 開關開發者介面。
- 單人訪客大廳可在「角色狀態」一鍵解鎖原版選角所列角色。
- 角色擲骰可設定為必定大成功。
- 戰鬥測試支援 1 至 8 個木樁，可設定血量與每回合回滿。
- 編輯屬性、等級、生命與理智，管理增益及異常狀態。
- 生成物品、編輯武器詞條並自訂裝備。
- 排定下一個事件或樓層，接取及完成任務。

## 遊戲截圖

### 角色參數

![角色參數](images/character.png)

### 物品生成

![物品生成](images/item-spawn.png)

### 武器詞條編輯

![武器詞條編輯](images/weapon-affixes.png)

### 自訂武器參數製作

![自訂武器參數製作](images/custom-equipment.png)

### 事件與樓層傳送

![事件與樓層傳送](images/travel.png)

### 任務委託觸發

![任務委託觸發](images/quests.png)


## 安裝

1. 安裝與遊戲相容的 BepInEx 5 Mono，啟動一次後關閉遊戲。
2. 從 [Releases](https://github.com/Hulin-Backrooms-Mods/backrooms-developer-mode/releases) 下載 BackroomsDeveloperMode-0.2.9.zip。
3. 解壓縮至遊戲根目錄，合併 BepInEx/plugins。移除同模組的舊版 DLL 後再啟動。

## 注意事項

此模組以單人訪客模式為目標。多人連線尚未驗證。公開版已編譯，尚未在一般玩家環境實測。
遊戲更新可能改變內部欄位。回報問題時請附遊戲及模組版本和 BepInEx/LogOutput.log 的相關錯誤，並先移除私人資訊。
開發者模式會修改當局資料，建議先備份存檔。此模組原名 The Backrooms Workshop。

## 原始碼

src 包含 C# 原始碼。編譯需使用合法安裝的遊戲及 BepInEx 參考組件。遊戲本體及素材的權利歸原權利人所有。

非官方模組。



## 版本驗證

以 Steam build 27806008 參考組件編譯，隔離副本確認模組初始化。完整遊戲流程尚未逐項實測。

此版本保留隔離測試帳戶與 -guest 測試副本限制。
