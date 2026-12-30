using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Plugin;
using HousePlayerList.Models;

namespace HousePlayerList;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // 視窗與偵測行為
    public bool AutoOpenInHouse { get; set; } = true;
    public bool AutoCloseOutsideHouse { get; set; } = true;
    public bool IncludeWorkshop { get; set; } = true;
    public bool IncludeOutdoorHousing { get; set; } = false;
    public bool AllowAnywhereDebugMode { get; set; } = false;

    // 玩家列表顯示設定
    public bool ShowSelfInList { get; set; } = false;
    public bool ShowHomeWorld { get; set; } = false;
    public bool ShowJob { get; set; } = true;
    public bool ShowCoordinates { get; set; } = false;
    public bool PinnedMarkedFirst { get; set; } = true;
    public PlayerSortMode SortMode { get; set; } = PlayerSortMode.DistanceAsc;

    // 3D 位置標記設定
    public bool EnableOverlay { get; set; } = true;
    public bool MarkAllByDefault { get; set; } = false;
    public bool ShowMarkerLabel { get; set; } = true;
    public bool ShowDistanceOnMarker { get; set; } = true;
    public bool ShowFloorHintOnMarker { get; set; } = true;
    public bool ShowVerticalBeam { get; set; } = true;
    public bool ShowTracerLine { get; set; } = false;
    public bool ShowOffscreenArrow { get; set; } = true;
    public float MarkerHeightOffset { get; set; } = 2.1f;
    public float FloorThreshold { get; set; } = 2.5f;
    public float OffscreenEdgePadding { get; set; } = 48f;
    public Vector4 MarkerColor { get; set; } = new(0.20f, 0.90f, 1.00f, 0.95f);
    public Vector4 TargetHighlightColor { get; set; } = new(1.00f, 0.82f, 0.20f, 1.00f);
    public Vector4 TracerColor { get; set; } = new(0.20f, 0.90f, 1.00f, 0.45f);

    // 2D 平面雷達設定
    public bool ShowRadar { get; set; } = true;
    public bool RadarRotateWithCamera { get; set; } = true;
    public bool ShowRadarLabelsForMarked { get; set; } = true;
    public float RadarRange { get; set; } = 25f;
    public float RadarSize { get; set; } = 180f;

    // 進屋提示音設定
    public bool EnableEnterSound { get; set; } = true;
    public int EnterSoundId { get; set; } = 1;
    public float EnterSoundCooldownSeconds { get; set; } = 1.5f;
    public bool EnterSoundIndoorOnly { get; set; } = true;
    public bool PrintEnterChatMessage { get; set; } = false;

    // 簡化模式與無背景設定
    public bool CompactMode { get; set; } = false;
    public bool CompactNoBackground { get; set; } = false;
    public bool CompactLockWindow { get; set; } = false;
    public bool CompactShowDistance { get; set; } = true;
    public bool CompactShowJob { get; set; } = false;

    // 預先封鎖名單與自動驅離設定
    public List<PreBlockEntry> PreBlockEntries { get; set; } = [];
    public bool MergeGameBlacklist { get; set; } = true;
    public bool EnableAutoEviction { get; set; } = false;
    public bool AutoEvictOnlyWhenAfk { get; set; } = false;
    public bool AutoEvictRequireManualConfirm { get; set; } = false;
    public bool AutoEvictInOutdoorHousing { get; set; } = false;
    public float AutoEvictCooldownSeconds { get; set; } = 15.0f;
    public int AutoEvictMaxRetriesPerVisit { get; set; } = 2;

    // 預先封鎖名單同步加入遊戲內建黑名單設定
    public bool AutoAddPreBlockedToGameBlacklist { get; set; } = false;
    public bool QuickBlockAlsoAddGameBlacklist { get; set; } = true;

    // 封鎖玩家顯示與警示設定
    public bool ShowBlockedPlayersPanel { get; set; } = true;
    public bool FilterOnlyBlockedPlayers { get; set; } = false;
    public bool PinBlockedFirst { get; set; } = true;
    public bool AutoMarkBlockedPlayers { get; set; } = true;
    public bool EnableBlockedAlertSound { get; set; } = true;
    public int BlockedAlertSoundId { get; set; } = 6;
    public bool PrintEvictionChatMessages { get; set; } = true;
    public Vector4 BlockedHighlightColor { get; set; } = new(1.00f, 0.28f, 0.28f, 1.00f);

    // 進階：右鍵選單多語系匹配關鍵字（空值時使用內建多語系關鍵字）
    public string CustomEvictMainMenuKeywords { get; set; } = string.Empty;
    public string CustomEvictSubMenuKeywords { get; set; } = string.Empty;
    public string CustomBlacklistMainMenuKeywords { get; set; } = string.Empty;
    public string CustomBlacklistSubMenuKeywords { get; set; } = string.Empty;

    [NonSerialized]
    private IDalamudPluginInterface? pluginInterface;

    public void Initialize(IDalamudPluginInterface pi)
    {
        this.pluginInterface = pi;
    }

    public void Save()
    {
        this.pluginInterface?.SavePluginConfig(this);
    }
}
