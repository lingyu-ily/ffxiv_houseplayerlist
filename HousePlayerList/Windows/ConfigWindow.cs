using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HousePlayerList.Core;
using HousePlayerList.Models;
using HousePlayerList.Services;

namespace HousePlayerList.Windows;

/// <summary>繁體中文插件設定視窗。</summary>
public sealed class ConfigWindow : Window
{
    private readonly Configuration config;
    private readonly HousingTrackerService tracker;
    private readonly SoundNotificationService soundService;
    private readonly PreBlockListService preBlockService;
    private readonly HousingEvictionService evictionService;

    // 預先封鎖名單表單與編輯狀態
    private string newBlockName = string.Empty;
    private string newBlockWorld = string.Empty;
    private string newBlockNote = string.Empty;
    private string blockSearchQuery = string.Empty;
    private string blockStatusFeedback = string.Empty;

    private PreBlockEntry? editingEntry;
    private string editingNoteBuffer = string.Empty;

    // 匯入／匯出文字框狀態
    private string importExportText = string.Empty;
    private string importFeedback = string.Empty;

    public ConfigWindow(
        Configuration config,
        HousingTrackerService tracker,
        SoundNotificationService soundService,
        PreBlockListService preBlockService,
        HousingEvictionService evictionService)
        : base("HousePlayerList 設定###HousePlayerListConfig")
    {
        this.config = config;
        this.tracker = tracker;
        this.soundService = soundService;
        this.preBlockService = preBlockService;
        this.evictionService = evictionService;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 380),
            MaximumSize = new Vector2(860, 960),
        };
        this.Size = new Vector2(560, 580);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("##ConfigTabs"))
            return;

        if (ImGui.BeginTabItem("一般與偵測"))
        {
            this.DrawGeneralTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("預先封鎖與自動驅離"))
        {
            this.DrawPreBlockTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("通知與提示音"))
        {
            this.DrawNotificationTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("3D 位置標記"))
        {
            this.DrawOverlayTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("2D 平面雷達"))
        {
            this.DrawRadarTab();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawPreBlockTab()
    {
        var changed = false;

        ImGui.TextDisabled("入屋自動驅離與遊戲黑名單同步設定");
        var enableAuto = this.config.EnableAutoEviction;
        if (ImGui.Checkbox("啟用名單玩家進屋自動驅離（預設關閉）", ref enableAuto))
        {
            this.config.EnableAutoEviction = enableAuto;
            changed = true;
        }

        var autoAddGameBlist = this.config.AutoAddPreBlockedToGameBlacklist;
        if (ImGui.Checkbox("偵測到預先封鎖名單玩家時自動加入遊戲內建黑名單（預設關閉）", ref autoAddGameBlist))
        {
            this.config.AutoAddPreBlockedToGameBlacklist = autoAddGameBlist;
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "當自訂預先封鎖名單內的玩家進入房屋且尚未在遊戲黑名單時，透過遊戲右鍵選單自動加入黑名單（全帳號封鎖，上限 200 人）。\n"
                + "• 受 FFXIV 7.0+ 機制限制，僅於目標實際出現在屋內／視野內時可加入。\n"
                + "• 共用下方「僅離開（AFK）」、「半自動確認」與「住宅區戶外」安全設定，且全地圖測試模式絕不自動執行。\n"
                + "• 若同時啟用自動驅離，會優先完成加入黑名單後再執行驅離。");
        }

        var quickBlockGameBlist = this.config.QuickBlockAlsoAddGameBlacklist;
        if (ImGui.Checkbox("主視窗快速封鎖彈窗預設勾選「同時加入遊戲內建黑名單」", ref quickBlockGameBlist))
        {
            this.config.QuickBlockAlsoAddGameBlacklist = quickBlockGameBlist;
            changed = true;
        }

        var onlyWhenAfk = this.config.AutoEvictOnlyWhenAfk;
        if (ImGui.Checkbox("僅在自己處於「離開（AFK）」狀態時才自動驅離／自動加入黑名單", ref onlyWhenAfk))
        {
            this.config.AutoEvictOnlyWhenAfk = onlyWhenAfk;
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("對應遊戲內「離開（AFK）」線上狀態（OnlineStatus 17）。非離開狀態下仍會警示與標記，但不會自動彈出右鍵選單。");
        }

        var manualConfirm = this.config.AutoEvictRequireManualConfirm;
        if (ImGui.Checkbox("半自動模式：自動點到確認視窗後停住，由我手動點擊「是」", ref manualConfirm))
        {
            this.config.AutoEvictRequireManualConfirm = manualConfirm;
            changed = true;
        }

        var evictOutdoor = this.config.AutoEvictInOutdoorHousing;
        if (ImGui.Checkbox("於住宅區戶外（庭院）亦允許自動驅離／自動加入黑名單（預設僅室內）", ref evictOutdoor))
        {
            this.config.AutoEvictInOutdoorHousing = evictOutdoor;
            changed = true;
        }

        var mergeGameBl = this.config.MergeGameBlacklist;
        if (ImGui.Checkbox("自動合併 FFXIV 遊戲內建黑名單（含同帳號分身）", ref mergeGameBl))
        {
            this.config.MergeGameBlacklist = mergeGameBl;
            changed = true;
        }

        var gameSnap = this.preBlockService.GetGameBlacklistSnapshot();
        ImGui.Indent(16f);
        if (gameSnap.IsAvailable)
        {
            var capacityText = gameSnap.MaxCount > 0
                ? $"{gameSnap.Count} / {gameSnap.MaxCount} 筆"
                : $"{gameSnap.Count} 筆";
            if (gameSnap.IsFull)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.45f, 0.30f, 1.0f), $"遊戲內建黑名單狀態：已讀取 {capacityText}（已達上限）");
            }
            else
            {
                ImGui.TextDisabled($"遊戲內建黑名單狀態：已讀取 {capacityText}");
            }

            if (gameSnap.Count > 0 && ImGui.TreeNode("預覽遊戲內建黑名單角色"))
            {
                if (ImGui.BeginChild("##GameBlacklistPreview", new Vector2(0, 96f), true))
                {
                    foreach (var name in gameSnap.CharacterNames)
                    {
                        ImGui.TextUnformatted(name);
                    }
                }

                ImGui.EndChild();
                ImGui.TreePop();
            }
        }
        else
        {
            ImGui.TextDisabled("遊戲內建黑名單狀態：目前尚未載入（登入角色後自動可用）");
        }

        ImGui.Unindent(16f);

        ImGui.Spacing();
        var cooldown = this.config.AutoEvictCooldownSeconds;
        ImGui.SetNextItemWidth(200f);
        if (ImGui.SliderFloat("同一目標驅離冷卻時間", ref cooldown, 5f, 120f, "%.0f 秒"))
        {
            this.config.AutoEvictCooldownSeconds = cooldown;
            changed = true;
        }

        var maxRetries = this.config.AutoEvictMaxRetriesPerVisit;
        ImGui.SetNextItemWidth(200f);
        if (ImGui.SliderInt("單次停留失敗重試上限", ref maxRetries, 1, 5))
        {
            this.config.AutoEvictMaxRetriesPerVisit = maxRetries;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled("封鎖玩家顯示、標記與警示通知");
        var showPanel = this.config.ShowBlockedPlayersPanel;
        if (ImGui.Checkbox("屋內有封鎖對象時於主視窗頂部顯示醒目警示面板", ref showPanel))
        {
            this.config.ShowBlockedPlayersPanel = showPanel;
            changed = true;
        }

        var pinBlocked = this.config.PinBlockedFirst;
        if (ImGui.Checkbox("將已封鎖玩家置頂排序", ref pinBlocked))
        {
            this.config.PinBlockedFirst = pinBlocked;
            changed = true;
        }

        var autoMarkBlocked = this.config.AutoMarkBlockedPlayers;
        if (ImGui.Checkbox("自動於 3D 畫面與 2D 雷達高亮標記已封鎖玩家", ref autoMarkBlocked))
        {
            this.config.AutoMarkBlockedPlayers = autoMarkBlocked;
            changed = true;
        }

        var blockedColor = this.config.BlockedHighlightColor;
        ImGui.SetNextItemWidth(220f);
        if (ImGui.ColorEdit4("封鎖對象警示色", ref blockedColor, ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            this.config.BlockedHighlightColor = blockedColor;
            changed = true;
        }

        var alertSound = this.config.EnableBlockedAlertSound;
        if (ImGui.Checkbox("偵測到封鎖名單玩家時播放專屬警示音", ref alertSound))
        {
            this.config.EnableBlockedAlertSound = alertSound;
            changed = true;
        }

        var soundIdx = Math.Clamp(this.config.BlockedAlertSoundId, SoundNotificationService.MinSoundId, SoundNotificationService.MaxSoundId) - 1;
        ImGui.SetNextItemWidth(170f);
        if (ImGui.Combo("封鎖警示音效", ref soundIdx, SoundNotificationService.SoundEffectLabels, SoundNotificationService.SoundEffectLabels.Length))
        {
            this.config.BlockedAlertSoundId = soundIdx + 1;
            changed = true;
        }

        ImGui.SameLine();
        if (ImGui.Button("試聽##BlockedSoundPreview"))
        {
            this.soundService.PlayChatSound(this.config.BlockedAlertSoundId);
        }

        var printEvict = this.config.PrintEvictionChatMessages;
        if (ImGui.Checkbox("於聊天視窗紀錄封鎖偵測與驅離結果", ref printEvict))
        {
            this.config.PrintEvictionChatMessages = printEvict;
            changed = true;
        }

        if (changed)
            this.config.Save();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        this.DrawPreBlockEntriesSection();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        this.DrawImportExportSection();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        this.DrawMenuDiagnosticsSection();
    }

    private void DrawPreBlockEntriesSection()
    {
        ImGui.TextDisabled($"自訂預先封鎖名單（共 {this.preBlockService.Entries.Count} 筆，啟用 {this.preBlockService.EnabledCount} 筆）");

        var availWidth = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(availWidth * 0.34f);
        ImGui.InputTextWithHint("##NewBlockName", "角色名稱（可含@伺服器）", ref this.newBlockName, 64);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(availWidth * 0.22f);
        ImGui.InputTextWithHint("##NewBlockWorld", "伺服器（可留空）", ref this.newBlockWorld, 32);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(MathF.Max(80f, availWidth * 0.44f - 62f));
        ImGui.InputTextWithHint("##NewBlockNote", "備註／原因", ref this.newBlockNote, 128);

        ImGui.SameLine();
        if (ImGui.Button("新增##AddPreBlock", new Vector2(46f, 0f)))
        {
            var (added, updated, entry) = this.preBlockService.AddOrUpdate(this.newBlockName, this.newBlockWorld, this.newBlockNote);
            if (entry == null)
            {
                this.blockStatusFeedback = "請輸入有效的角色名稱。";
            }
            else
            {
                this.blockStatusFeedback = added
                    ? $"已新增：{entry.DisplayTarget}"
                    : (updated ? $"已更新：{entry.DisplayTarget}" : $"{entry.DisplayTarget} 已存在名單中。");
                this.newBlockName = string.Empty;
                this.newBlockWorld = string.Empty;
                this.newBlockNote = string.Empty;
            }
        }

        if (!string.IsNullOrEmpty(this.blockStatusFeedback))
        {
            ImGui.TextDisabled(this.blockStatusFeedback);
        }

        ImGui.SetNextItemWidth(availWidth);
        ImGui.InputTextWithHint("##FilterPreBlock", "篩選名單（角色名稱 / 伺服器 / 備註）...", ref this.blockSearchQuery, 64);

        var tableFlags = ImGuiTableFlags.BordersInnerH
            | ImGuiTableFlags.RowBg
            | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.Resizable
            | ImGuiTableFlags.SizingStretchProp;

        var tableHeight = Math.Clamp(44f + (this.preBlockService.Entries.Count * 26f), 110f, 220f);
        if (ImGui.BeginTable("##PreBlockTable", 4, tableFlags, new Vector2(0f, tableHeight)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("啟用", ImGuiTableColumnFlags.WidthFixed, 38f);
            ImGui.TableSetupColumn("對象", ImGuiTableColumnFlags.WidthStretch, 1.3f);
            ImGui.TableSetupColumn("備註", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 84f);
            ImGui.TableHeadersRow();

            var query = this.blockSearchQuery.Trim();
            PreBlockEntry? entryToRemove = null;

            for (var i = 0; i < this.preBlockService.Entries.Count; i++)
            {
                var entry = this.preBlockService.Entries[i];
                if (!string.IsNullOrEmpty(query)
                    && !entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !entry.HomeWorld.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !entry.Note.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ImGui.TableNextRow();
                ImGui.PushID(i);

                ImGui.TableNextColumn();
                var enabled = entry.Enabled;
                if (ImGui.Checkbox("##EntryEnabled", ref enabled))
                {
                    this.preBlockService.UpdateEntry(entry, entry.Note, enabled);
                }

                ImGui.TableNextColumn();
                if (entry.Enabled)
                    ImGui.TextUnformatted(entry.DisplayTarget);
                else
                    ImGui.TextDisabled(entry.DisplayTarget);

                ImGui.TableNextColumn();
                if (ReferenceEquals(this.editingEntry, entry))
                {
                    ImGui.SetNextItemWidth(-1f);
                    ImGui.InputText("##EditNoteInput", ref this.editingNoteBuffer, 128);
                }
                else
                {
                    ImGui.TextDisabled(string.IsNullOrEmpty(entry.Note) ? "-" : entry.Note);
                }

                ImGui.TableNextColumn();
                if (ReferenceEquals(this.editingEntry, entry))
                {
                    if (ImGui.SmallButton("存"))
                    {
                        this.preBlockService.UpdateEntry(entry, this.editingNoteBuffer, entry.Enabled);
                        this.editingEntry = null;
                    }

                    ImGui.SameLine();
                    if (ImGui.SmallButton("消"))
                    {
                        this.editingEntry = null;
                    }
                }
                else
                {
                    if (ImGui.SmallButton("編"))
                    {
                        this.editingEntry = entry;
                        this.editingNoteBuffer = entry.Note;
                    }

                    ImGui.SameLine();
                    if (ImGui.SmallButton("刪"))
                    {
                        entryToRemove = entry;
                    }
                }

                ImGui.PopID();
            }

            if (entryToRemove != null)
            {
                if (ReferenceEquals(this.editingEntry, entryToRemove))
                    this.editingEntry = null;
                this.preBlockService.RemoveEntry(entryToRemove);
            }

            ImGui.EndTable();
        }
    }

    private void DrawImportExportSection()
    {
        if (!ImGui.CollapsingHeader("純文字批次匯入 / 匯出###PreBlockImportExport"))
            return;

        ImGui.TextWrapped("每行一筆，格式：角色名稱[@伺服器] [| 備註]。以 # 或 // 開頭的行將視為註解自動忽略。");

        if (ImGui.Button("匯出目前名單"))
        {
            this.importExportText = this.preBlockService.ExportPlainText();
            this.importFeedback = $"已匯出 {this.preBlockService.Entries.Count} 筆至下方文字框。";
        }

        ImGui.SameLine();
        if (ImGui.Button("複製到剪貼簿"))
        {
            var exported = string.IsNullOrWhiteSpace(this.importExportText)
                ? this.preBlockService.ExportPlainText()
                : this.importExportText;
            this.importExportText = exported;
            ImGui.SetClipboardText(exported);
            this.importFeedback = "已複製純文字名單至剪貼簿。";
        }

        ImGui.SameLine();
        if (ImGui.Button("從剪貼簿貼上"))
        {
            this.importExportText = ImGui.GetClipboardText() ?? string.Empty;
            this.importFeedback = "已從剪貼簿貼上內容，請按「合併匯入」或「覆蓋匯入」。";
        }

        ImGui.InputTextMultiline("##ImportExportText", ref this.importExportText, 16384, new Vector2(-1f, 130f));

        if (ImGui.Button("合併匯入"))
        {
            var summary = this.preBlockService.ImportPlainText(this.importExportText, replaceAll: false);
            this.importFeedback = $"合併匯入完成：新增 {summary.AddedCount}、更新 {summary.UpdatedCount}、略過重複 {summary.SkippedCount}、無效行 {summary.InvalidLineCount}。";
        }

        ImGui.SameLine();
        if (ImGui.Button("覆蓋匯入"))
        {
            var summary = this.preBlockService.ImportPlainText(this.importExportText, replaceAll: true);
            this.importFeedback = $"覆蓋匯入完成：共匯入 {summary.AddedCount} 筆，無效行 {summary.InvalidLineCount}。";
        }

        if (!string.IsNullOrEmpty(this.importFeedback))
        {
            ImGui.TextDisabled(this.importFeedback);
        }
    }

    private void DrawMenuDiagnosticsSection()
    {
        if (!ImGui.CollapsingHeader("進階：繁中服右鍵選單關鍵字與診斷擷取###PreBlockDiagnostics"))
            return;

        ImGui.TextWrapped("自動驅離與同步加入遊戲黑名單會比對遊戲右鍵選單與子選單文字。預設已內建繁中／簡中／英／日常見譯名；若繁中服實際選項文字不同，請先在屋內對任一玩家按右鍵展開子選單，再從下方直接一鍵套用。");

        var mainKw = this.config.CustomEvictMainMenuKeywords;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputTextWithHint("驅離主選單關鍵字（逗號分隔，留空用預設）", string.Join(", ", ContextMenuMatcher.DefaultMainMenuKeywords), ref mainKw, 256))
        {
            this.config.CustomEvictMainMenuKeywords = mainKw;
            this.config.Save();
        }

        var subKw = this.config.CustomEvictSubMenuKeywords;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputTextWithHint("驅離子選單關鍵字（逗號分隔，留空用預設）", string.Join(", ", ContextMenuMatcher.DefaultSubMenuKeywords), ref subKw, 256))
        {
            this.config.CustomEvictSubMenuKeywords = subKw;
            this.config.Save();
        }

        var blistMainKw = this.config.CustomBlacklistMainMenuKeywords;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputTextWithHint(
                "黑名單主選單關鍵字（直出或子選單入口，留空用預設）",
                string.Join(", ", ContextMenuMatcher.DefaultBlacklistDirectKeywords),
                ref blistMainKw,
                256))
        {
            this.config.CustomBlacklistMainMenuKeywords = blistMainKw;
            this.config.Save();
        }

        var blistSubKw = this.config.CustomBlacklistSubMenuKeywords;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputTextWithHint(
                "黑名單子選單關鍵字（逗號分隔，留空用預設）",
                string.Join(", ", ContextMenuMatcher.DefaultBlacklistDirectKeywords),
                ref blistSubKw,
                256))
        {
            this.config.CustomBlacklistSubMenuKeywords = blistSubKw;
            this.config.Save();
        }

        if (ImGui.SmallButton("重設為內建多語系關鍵字"))
        {
            this.config.CustomEvictMainMenuKeywords = string.Empty;
            this.config.CustomEvictSubMenuKeywords = string.Empty;
            this.config.CustomBlacklistMainMenuKeywords = string.Empty;
            this.config.CustomBlacklistSubMenuKeywords = string.Empty;
            this.config.Save();
        }

        ImGui.Spacing();
        var mainSnap = this.evictionService.LastMainMenuSnapshot;
        var subSnap = this.evictionService.LastSubMenuSnapshot;

        if (mainSnap.Count == 0 && subSnap.Count == 0)
        {
            ImGui.TextDisabled("尚未擷取到右鍵選單快照（於屋內對任一玩家點右鍵後會自動更新，或輸入 /hpl block dump）。");
            return;
        }

        if (mainSnap.Count > 0)
        {
            ImGui.TextDisabled($"最近擷取主右鍵選單（{mainSnap.Count} 項）：");
            foreach (var item in mainSnap)
            {
                ImGui.PushID($"DiagMain_{item.Index}");
                ImGui.TextUnformatted($"[{item.Index}] {item.Label} (Sub={item.IsSubMenu}, Dis={item.IsDisabled})");
                if (!string.IsNullOrWhiteSpace(item.Label))
                {
                    if (item.IsSubMenu)
                    {
                        ImGui.SameLine();
                        if (ImGui.SmallButton("套用為驅離主選單"))
                        {
                            this.config.CustomEvictMainMenuKeywords = item.Label;
                            this.config.Save();
                        }
                    }

                    ImGui.SameLine();
                    if (ImGui.SmallButton("套用為黑名單主選單"))
                    {
                        this.config.CustomBlacklistMainMenuKeywords = item.Label;
                        this.config.Save();
                    }
                }

                ImGui.PopID();
            }
        }

        if (subSnap.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled($"最近擷取子選單（{subSnap.Count} 項）：");
            foreach (var item in subSnap)
            {
                ImGui.PushID($"DiagSub_{item.Index}");
                ImGui.TextUnformatted($"[{item.Index}] {item.Label} (Dis={item.IsDisabled})");
                if (!string.IsNullOrWhiteSpace(item.Label))
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton("套用為驅離子選單"))
                    {
                        this.config.CustomEvictSubMenuKeywords = item.Label;
                        this.config.Save();
                    }

                    ImGui.SameLine();
                    if (ImGui.SmallButton("套用為黑名單子選單"))
                    {
                        this.config.CustomBlacklistSubMenuKeywords = item.Label;
                        this.config.Save();
                    }
                }

                ImGui.PopID();
            }
        }
    }

    private void DrawGeneralTab()
    {
        var changed = false;

        ImGui.TextDisabled("視窗自動開關");
        var autoOpen = this.config.AutoOpenInHouse;
        if (ImGui.Checkbox("進入房屋時自動開啟列表視窗", ref autoOpen))
        {
            this.config.AutoOpenInHouse = autoOpen;
            changed = true;
        }

        var autoClose = this.config.AutoCloseOutsideHouse;
        if (ImGui.Checkbox("離開房屋時自動關閉列表視窗", ref autoClose))
        {
            this.config.AutoCloseOutsideHouse = autoClose;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled("房屋區域偵測範圍");
        var includeWorkshop = this.config.IncludeWorkshop;
        if (ImGui.Checkbox("包含部隊地下工房", ref includeWorkshop))
        {
            this.config.IncludeWorkshop = includeWorkshop;
            changed = true;
        }

        var includeOutdoor = this.config.IncludeOutdoorHousing;
        if (ImGui.Checkbox("包含住宅區戶外（庭院與住宅區道路）", ref includeOutdoor))
        {
            this.config.IncludeOutdoorHousing = includeOutdoor;
            changed = true;
        }

        var debugAnywhere = this.config.AllowAnywhereDebugMode;
        if (ImGui.Checkbox("全地圖測試模式（在非房屋地圖亦啟用列表與標記）", ref debugAnywhere))
        {
            this.config.AllowAnywhereDebugMode = debugAnywhere;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled("列表顯示欄位");
        var showSelf = this.config.ShowSelfInList;
        if (ImGui.Checkbox("在列表中顯示自己", ref showSelf))
        {
            this.config.ShowSelfInList = showSelf;
            changed = true;
        }

        var showWorld = this.config.ShowHomeWorld;
        if (ImGui.Checkbox("顯示伺服器名稱（名稱@伺服器）", ref showWorld))
        {
            this.config.ShowHomeWorld = showWorld;
            changed = true;
        }

        var showJob = this.config.ShowJob;
        if (ImGui.Checkbox("顯示職業縮寫欄位", ref showJob))
        {
            this.config.ShowJob = showJob;
            changed = true;
        }

        var showCoords = this.config.ShowCoordinates;
        if (ImGui.Checkbox("顯示精確座標 (X, Y, Z) 欄位", ref showCoords))
        {
            this.config.ShowCoordinates = showCoords;
            changed = true;
        }

        var pinMarked = this.config.PinnedMarkedFirst;
        if (ImGui.Checkbox("將已標記的玩家置頂排序", ref pinMarked))
        {
            this.config.PinnedMarkedFirst = pinMarked;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled("簡化模式與外觀");
        var compactMode = this.config.CompactMode;
        if (ImGui.Checkbox("啟用簡化模式（僅顯示玩家列表）", ref compactMode))
        {
            this.config.CompactMode = compactMode;
            changed = true;
        }

        var compactNoBg = this.config.CompactNoBackground;
        if (ImGui.Checkbox("簡化模式無背景（透明背景並隱藏標題列與邊框）", ref compactNoBg))
        {
            this.config.CompactNoBackground = compactNoBg;
            changed = true;
        }

        var compactLock = this.config.CompactLockWindow;
        if (ImGui.Checkbox("鎖定簡化模式視窗位置與大小", ref compactLock))
        {
            this.config.CompactLockWindow = compactLock;
            changed = true;
        }

        var compactShowDist = this.config.CompactShowDistance;
        if (ImGui.Checkbox("簡化模式顯示距離與樓層", ref compactShowDist))
        {
            this.config.CompactShowDistance = compactShowDist;
            changed = true;
        }

        var compactShowJob = this.config.CompactShowJob;
        if (ImGui.Checkbox("簡化模式顯示職業縮寫", ref compactShowJob))
        {
            this.config.CompactShowJob = compactShowJob;
            changed = true;
        }

        ImGui.TextDisabled("提示：簡化模式內按右鍵可隨時切換無背景、鎖定或切回完整模式，亦可輸入 /hpl compact 或 /hpl bg。");

        if (changed)
            this.config.Save();
    }

    private void DrawNotificationTab()
    {
        var changed = false;

        ImGui.TextDisabled("玩家進入房屋提示音");
        var enableSound = this.config.EnableEnterSound;
        if (ImGui.Checkbox("玩家進入房屋時播放提示音", ref enableSound))
        {
            this.config.EnableEnterSound = enableSound;
            changed = true;
        }

        var soundIdx = Math.Clamp(this.config.EnterSoundId, SoundNotificationService.MinSoundId, SoundNotificationService.MaxSoundId) - 1;
        ImGui.SetNextItemWidth(180f);
        if (ImGui.Combo("提示音效", ref soundIdx, SoundNotificationService.SoundEffectLabels, SoundNotificationService.SoundEffectLabels.Length))
        {
            this.config.EnterSoundId = soundIdx + 1;
            changed = true;
        }

        ImGui.SameLine();
        if (ImGui.Button("試聽"))
        {
            this.soundService.PlayChatSound(this.config.EnterSoundId);
        }

        var cooldown = this.config.EnterSoundCooldownSeconds;
        if (ImGui.SliderFloat("提示音冷卻時間", ref cooldown, 0.0f, 10.0f, "%.1f 秒"))
        {
            this.config.EnterSoundCooldownSeconds = cooldown;
            changed = true;
        }

        var indoorOnly = this.config.EnterSoundIndoorOnly;
        if (ImGui.Checkbox("僅在房屋室內與地下工房觸發（排除住宅區戶外與全地圖測試模式）", ref indoorOnly))
        {
            this.config.EnterSoundIndoorOnly = indoorOnly;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextDisabled("聊天室通知（選配）");
        var printChat = this.config.PrintEnterChatMessage;
        if (ImGui.Checkbox("玩家進入房屋時同步於聊天視窗顯示提示訊息", ref printChat))
        {
            this.config.PrintEnterChatMessage = printChat;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextWrapped("說明：自己剛進入房屋的前 2 秒會自動靜默載入既有屋內玩家，不會誤觸提示音；提示音效音量跟隨遊戲內「系統音效」設定。");

        if (changed)
            this.config.Save();
    }

    private void DrawOverlayTab()
    {
        var changed = false;

        var enableOverlay = this.config.EnableOverlay;
        if (ImGui.Checkbox("啟用 3D 畫面位置標記", ref enableOverlay))
        {
            this.config.EnableOverlay = enableOverlay;
            changed = true;
        }

        var markAllDefault = this.config.MarkAllByDefault;
        if (ImGui.Checkbox("進屋時預設標記所有屋內玩家（無須手動勾選）", ref markAllDefault))
        {
            this.config.MarkAllByDefault = markAllDefault;
            changed = true;
        }

        ImGui.Spacing();
        var showLabel = this.config.ShowMarkerLabel;
        if (ImGui.Checkbox("顯示角色名稱標籤", ref showLabel))
        {
            this.config.ShowMarkerLabel = showLabel;
            changed = true;
        }

        var showDist = this.config.ShowDistanceOnMarker;
        if (ImGui.Checkbox("在標籤顯示距離（公尺）", ref showDist))
        {
            this.config.ShowDistanceOnMarker = showDist;
            changed = true;
        }

        var showFloor = this.config.ShowFloorHintOnMarker;
        if (ImGui.Checkbox("在標籤顯示樓層提示（▲樓上 / ▼樓下）", ref showFloor))
        {
            this.config.ShowFloorHintOnMarker = showFloor;
            changed = true;
        }

        var showBeam = this.config.ShowVerticalBeam;
        if (ImGui.Checkbox("顯示腳底至頭頂垂直導引線", ref showBeam))
        {
            this.config.ShowVerticalBeam = showBeam;
            changed = true;
        }

        var showTracer = this.config.ShowTracerLine;
        if (ImGui.Checkbox("顯示從自己連向目標的導引線", ref showTracer))
        {
            this.config.ShowTracerLine = showTracer;
            changed = true;
        }

        var showOffscreen = this.config.ShowOffscreenArrow;
        if (ImGui.Checkbox("目標在視野外或背後時，於螢幕邊緣顯示方向箭頭", ref showOffscreen))
        {
            this.config.ShowOffscreenArrow = showOffscreen;
            changed = true;
        }

        ImGui.Spacing();
        var heightOffset = this.config.MarkerHeightOffset;
        if (ImGui.SliderFloat("頭頂標記高度偏移", ref heightOffset, 0.5f, 4.0f, "%.1f m"))
        {
            this.config.MarkerHeightOffset = heightOffset;
            changed = true;
        }

        var floorThreshold = this.config.FloorThreshold;
        if (ImGui.SliderFloat("樓層高度差判定閾值", ref floorThreshold, 1.0f, 6.0f, "%.1f m"))
        {
            this.config.FloorThreshold = floorThreshold;
            changed = true;
        }

        var edgePadding = this.config.OffscreenEdgePadding;
        if (ImGui.SliderFloat("螢幕外箭頭邊緣內縮距離", ref edgePadding, 20f, 140f, "%.0f px"))
        {
            this.config.OffscreenEdgePadding = edgePadding;
            changed = true;
        }

        ImGui.Spacing();
        var markerColor = this.config.MarkerColor;
        if (ImGui.ColorEdit4("標記主色", ref markerColor, ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            this.config.MarkerColor = markerColor;
            changed = true;
        }

        var targetColor = this.config.TargetHighlightColor;
        if (ImGui.ColorEdit4("目前目標高亮色", ref targetColor, ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            this.config.TargetHighlightColor = targetColor;
            changed = true;
        }

        var tracerColor = this.config.TracerColor;
        if (ImGui.ColorEdit4("導引線顏色", ref tracerColor, ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            this.config.TracerColor = tracerColor;
            changed = true;
        }

        ImGui.Spacing();
        if (ImGui.Button("立即清除目前所有標記"))
        {
            this.tracker.ClearMarks();
        }

        if (changed)
            this.config.Save();
    }

    private void DrawRadarTab()
    {
        var changed = false;

        var showRadar = this.config.ShowRadar;
        if (ImGui.Checkbox("於主視窗內顯示 2D 房屋平面雷達", ref showRadar))
        {
            this.config.ShowRadar = showRadar;
            changed = true;
        }

        var rotateCam = this.config.RadarRotateWithCamera;
        if (ImGui.Checkbox("雷達隨鏡頭方向旋轉（關閉則固定北方朝上）", ref rotateCam))
        {
            this.config.RadarRotateWithCamera = rotateCam;
            changed = true;
        }

        var showRadarLabels = this.config.ShowRadarLabelsForMarked;
        if (ImGui.Checkbox("於雷達上顯示已標記玩家名稱", ref showRadarLabels))
        {
            this.config.ShowRadarLabelsForMarked = showRadarLabels;
            changed = true;
        }

        var radarRange = this.config.RadarRange;
        if (ImGui.SliderFloat("雷達偵測半徑", ref radarRange, 8f, 60f, "%.0f m"))
        {
            this.config.RadarRange = radarRange;
            changed = true;
        }

        var radarSize = this.config.RadarSize;
        if (ImGui.SliderFloat("雷達畫面尺寸", ref radarSize, 120f, 320f, "%.0f px"))
        {
            this.config.RadarSize = radarSize;
            changed = true;
        }

        if (changed)
            this.config.Save();
    }
}
