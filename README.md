# HousePlayerList（FFXIV 繁中服 Dalamud 插件）

在《Final Fantasy XIV》繁體中文服（7.30 / Dalamud **API Level 13**）進入房屋室內時，自動顯示屋內所有玩家列表，並提供 **3D 畫面透視標記**、**螢幕外方向箭頭**、**2D 房屋平面雷達**，以及**預先封鎖名單與入屋自動驅離**功能。

> [!NOTE]
> 所有 3D 標記、2D 雷達與名單檢視皆僅於本機端透過 ImGui 繪製。若啟用選配的「入屋自動驅離」功能，則會透過遊戲原生的次級指令選單觸發 FFXIV 7.0+ 官方「強制請離／禁止進入名單」流程（僅於您具備房屋強制請離權限時生效）。

## 主要功能

- **房屋室內自動偵測**：進入個人房、部隊房（S/M/L）、公寓、部隊個人房或部隊地下工房時自動開啟列表，離開房屋時自動隱藏視窗與標記（可於設定自訂，亦支援住宅區戶外與全地圖測試模式）。
- **屋內玩家列表**：
  - 即時顯示屋內總人數、角色名稱、伺服器（可選）、職業縮寫、3D 距離與樓層高低差（`同層` / `▲樓上` / `▼樓下`）、座標（可選）。
  - 支援關鍵字搜尋（角色名 / 伺服器 / 職業名稱 / 封鎖備註）與多種排序（距離、名稱、高度、職業、已封鎖／已標記置頂）。
  - 左鍵點擊玩家名稱或「選取」按鈕即可直接選取該玩家為遊戲目標。
- **預先封鎖名單、遊戲黑名單同步與入屋自動驅離**：
  - 支援預先登記 `角色名稱` 或 `角色名稱@伺服器` 與每筆備註／封鎖原因，並支援設定頁純文字批次匯入／匯出與主視窗一鍵加入。
  - 支援合併讀取 **FFXIV 遊戲內建黑名單**（依 `AccountId` / `ContentId` 精準比對，含同帳號分身），並顯示目前黑名單筆數與上限。
  - 支援**同步加入遊戲內建黑名單**：可於主視窗按「封」彈窗勾選同時加入遊戲黑名單、於設定頁開啟預先名單玩家進屋時自動加入遊戲黑名單（預設關閉，共用 AFK 與半自動手動確認安全設定），或透過封鎖警示區／玩家列表「黑」按鈕與 `/hpl block blist <名稱>` 手動補加；若同時啟用自動驅離，會優先完成加入遊戲黑名單再執行驅離。
  - 支援**入屋自動驅離**（預設關閉），可設定**僅在自己處於「離開（AFK）」狀態時才執行**、**半自動確認模式（停在確認視窗手動點「是」）**、僅室內或包含庭院、防重複冷卻與重試上限。
  - 主視窗提供自動驅離總開關、僅看已封鎖篩選與屋內封鎖警示區（可手動立即驅離、加入遊戲黑名單、本次略過或移出名單），並提供右鍵選單診斷工具（`/hpl block dump`）以校對繁中服驅離與黑名單選單字串。
- **簡化模式與無背景 HUD**：
  - 一鍵切換為僅顯示玩家列表的精簡視窗，隱藏狀態列、工具列與 2D 雷達。
  - 支援切換 **無背景（透明背景＋隱藏標題列與邊框＋文字陰影）** 與視窗位置鎖定，可於視窗內按右鍵開啟快速選單隨時切換。
- **玩家進屋提示音**：
  - 當其他玩家進入房屋時播放遊戲內建音效（`<se.1>`–`<se.16>`，可於設定選擇與試聽），內建進屋前 2 秒暖機防誤觸與冷卻保護，亦可選配於聊天視窗顯示提示訊息。
- **3D 世界位置標記**：
  - 支援針對單一玩家勾選標記、一鍵「全部標記」或「進屋預設標記所有人」，命中封鎖名單的玩家可自動以醒目警示色標記。
  - 顯示頭頂菱形標示、垂直導引線、名稱/距離/樓層標籤，並可選擇繪製連向目標的導引線。
  - 當被標記的玩家位於鏡頭後方或視野外時，於螢幕邊緣顯示方向箭頭與距離標籤。
- **內嵌 2D 房屋平面雷達**：
  - 以自己為中心顯示所有屋內玩家位置，支援「跟隨鏡頭旋轉」或「固定北方朝上」。
  - 以圖形區分樓層（`●` 同層、`▲` 樓上、`▼` 樓下），並高亮顯示封鎖對象、被標記或目前選取的玩家。

## 遊戲內指令

| 指令 | 說明 |
| :--- | :--- |
| `/hpl` 或 `/houseplayerlist` | 開啟 / 關閉房屋玩家列表主視窗 |
| `/hpl config` | 開啟設定視窗 |
| `/hpl compact` | 切換簡化模式（僅顯示玩家列表）與完整模式 |
| `/hpl bg` | 切換簡化模式無背景（透明背景） |
| `/hpl lock` | 鎖定 / 解除鎖定簡化模式視窗位置與大小 |
| `/hpl sound` | 開啟 / 關閉玩家進屋提示音 |
| `/hpl markall` | 一鍵標記目前屋內所有玩家 |
| `/hpl clear` | 清除所有玩家位置標記 |
| `/hpl block` 或 `/hpl block list` | 顯示預先封鎖名單摘要、遊戲黑名單整合與自動驅離狀態 |
| `/hpl block add <名稱[@伺服器]> [\| 備註]` | 新增或更新預先封鎖名單項目 |
| `/hpl block remove <名稱[@伺服器] 或 編號>` | 從預先封鎖名單移除項目 |
| `/hpl block clear confirm` | 清空自訂預先封鎖名單 |
| `/hpl block auto [on\|off]` | 切換或設定入屋自動驅離總開關 |
| `/hpl block autoblist [on\|off]` | 切換或設定預先封鎖名單進屋自動加入遊戲黑名單 |
| `/hpl block afk [on\|off]` | 切換或設定「僅在離開（AFK）狀態執行自動驅離／自動加入黑名單」 |
| `/hpl block blist <屋內玩家名稱>` | 手動透過遊戲右鍵選單將屋內指定玩家加入遊戲黑名單 |
| `/hpl block kick <屋內玩家名稱>` | 手動立即觸發驅離屋內指定玩家 |
| `/hpl block dump` | 輸出最近一次開啟的右鍵選單項目（供繁中服選單字串校對） |

## 安裝與載入方式（繁中服 Dalamud API 13）

1. 完成建置後，取得以下任一產物：
   - 開發目錄：`HousePlayerList\bin\x64\Release\`
   - 打包壓縮檔：`HousePlayerList\bin\x64\Release\HousePlayerList\latest.zip`
2. 於繁中服遊戲內輸入 `/xlsettings` → **實驗性功能（Experimental）** → **開發插件位置（Dev Plugin Locations）**，新增 `HousePlayerList\bin\x64\Release` 目錄（或指定其中的 `HousePlayerList.dll`）。
3. 輸入 `/xlplugins` 啟用 **HousePlayerList** 即可使用。

## 自行建置指南

### 環境需求

- Windows x64
- .NET 9.0 或 .NET 10.0 SDK
- 繁中服 Dalamud API 13 參考組件（可使用內附腳本一鍵下載）

### 建置與測試指令

```powershell
# 1. 下載繁中服 API 13 官方 CI 參考組件至 .tools\dalamud-api13
powershell -ExecutionPolicy Bypass -File .\scripts\setup-tc-dalamud.ps1

# 2. 編譯 Release（x64）並由 DalamudPackager 產出 latest.zip
# 若未設定 $env:DALAMUD_HOME，專案會自動使用 .tools\dalamud-api13\
dotnet build .\HousePlayerList\HousePlayerList.csproj -c Release -p:Platform=x64

# 3. 執行純邏輯單元測試
dotnet test .\HousePlayerList.Tests\HousePlayerList.Tests.csproj -c Release
```

若您本機已有繁中服 Dalamud 目錄，也可直接設定環境變數建置：

```powershell
$env:DALAMUD_HOME = "C:\path\to\your\tc-dalamud"
dotnet build .\HousePlayerList\HousePlayerList.csproj -c Release -p:Platform=x64
```
