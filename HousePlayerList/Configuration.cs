using System;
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
