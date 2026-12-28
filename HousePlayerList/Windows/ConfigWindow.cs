using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HousePlayerList.Services;

namespace HousePlayerList.Windows;

/// <summary>繁體中文插件設定視窗。</summary>
public sealed class ConfigWindow : Window
{
    private readonly Configuration config;
    private readonly HousingTrackerService tracker;
    private readonly SoundNotificationService soundService;

    public ConfigWindow(
        Configuration config,
        HousingTrackerService tracker,
        SoundNotificationService soundService)
        : base("HousePlayerList 設定###HousePlayerListConfig")
    {
        this.config = config;
        this.tracker = tracker;
        this.soundService = soundService;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(400, 340),
            MaximumSize = new Vector2(720, 900),
        };
        this.Size = new Vector2(480, 500);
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
