using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Lumina.Excel.Sheets;

namespace HousePlayerList.Services;

/// <summary>相機位置與基底向量資訊。</summary>
public readonly record struct CameraBasis(
    bool IsValid,
    Vector3 Position,
    Vector3 Forward,
    Vector3 Right,
    Vector3 Up);

/// <summary>負責偵測房屋區域、維護屋內玩家清單快照與標記狀態。</summary>
public sealed class HousingTrackerService
{
    private const uint TerritoryIntendedUseHousingOutdoor = 13;
    private const uint TerritoryIntendedUseHousingIndoor = 14;
    private static readonly TimeSpan EntranceWarmupDuration = TimeSpan.FromSeconds(2.0);

    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly ITargetManager targetManager;
    private readonly IDataManager dataManager;
    private readonly IPluginLog log;
    private readonly Configuration config;

    private readonly HashSet<uint> markedEntityIds = [];
    private readonly List<HousePlayerInfo> players = [];
    private readonly PlayerEntranceDetector entranceDetector = new();

    private bool wasInHousing;
    private ushort lastTerritoryType;

    public HousingTrackerService(
        IClientState clientState,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IDataManager dataManager,
        IPluginLog log,
        Configuration config)
    {
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.targetManager = targetManager;
        this.dataManager = dataManager;
        this.log = log;
        this.config = config;
    }

    public HousingZoneKind CurrentZoneKind { get; private set; } = HousingZoneKind.None;
    public bool IsInActiveZone => this.CurrentZoneKind != HousingZoneKind.None;
    public IReadOnlyList<HousePlayerInfo> Players => this.players;
    public Vector3 LocalPlayerPosition { get; private set; }
    public uint LocalPlayerEntityId { get; private set; }
    public int MarkedCount => this.markedEntityIds.Count;
    public string CurrentZoneDisplayName => this.CurrentZoneKind switch
    {
        HousingZoneKind.Indoor => "房屋室內",
        HousingZoneKind.Workshop => "部隊地下工房",
        HousingZoneKind.Outdoor => "住宅區戶外",
        HousingZoneKind.DebugAnywhere => "全地圖測試模式",
        _ => "非房屋區域",
    };

    public event Action<bool>? HousingStateChanged;
    public event Action<IReadOnlyList<HousePlayerInfo>, bool>? PlayersEntered;

    public void Update()
    {
        if (!this.clientState.IsLoggedIn)
        {
            this.SetZoneKind(HousingZoneKind.None);
            this.players.Clear();
            this.markedEntityIds.Clear();
            this.entranceDetector.Reset();
            return;
        }

        var territoryType = this.clientState.TerritoryType;
        if (territoryType != this.lastTerritoryType)
        {
            this.lastTerritoryType = territoryType;
            this.markedEntityIds.Clear();
            this.entranceDetector.Reset();
        }

        var zoneKind = this.DetectZoneKind(territoryType);
        this.SetZoneKind(zoneKind);

        if (!this.IsInActiveZone)
        {
            this.players.Clear();
            return;
        }

        this.RefreshPlayers();
    }

    public bool IsMarked(uint entityId) => this.markedEntityIds.Contains(entityId);

    public bool ShouldRenderMarker(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer)
            return false;

        return this.config.MarkAllByDefault || this.markedEntityIds.Contains(player.EntityId);
    }

    public void ToggleMark(uint entityId)
    {
        if (entityId == 0 || entityId == this.LocalPlayerEntityId)
            return;

        if (!this.markedEntityIds.Add(entityId))
        {
            this.markedEntityIds.Remove(entityId);
        }

        this.SyncMarkedFlags();
    }

    public void SetMark(uint entityId, bool marked)
    {
        if (entityId == 0 || entityId == this.LocalPlayerEntityId)
            return;

        if (marked)
            this.markedEntityIds.Add(entityId);
        else
            this.markedEntityIds.Remove(entityId);

        this.SyncMarkedFlags();
    }

    public void MarkAll()
    {
        foreach (var player in this.players)
        {
            if (!player.IsLocalPlayer && player.EntityId != 0)
                this.markedEntityIds.Add(player.EntityId);
        }

        this.SyncMarkedFlags();
    }

    public void ClearMarks()
    {
        this.markedEntityIds.Clear();
        this.SyncMarkedFlags();
    }

    public bool TargetPlayer(uint entityId)
    {
        if (entityId == 0)
            return false;

        foreach (var obj in this.objectTable)
        {
            if (obj is IPlayerCharacter pc && pc.EntityId == entityId)
            {
                this.targetManager.Target = pc;
                return true;
            }
        }

        return false;
    }

    public unsafe CameraBasis GetCameraBasis()
    {
        try
        {
            var camMgr = CameraManager.Instance();
            if (camMgr == null)
                return default;

            var camera = camMgr->CurrentCamera;
            if (camera == null)
                return default;

            var pos = (Vector3)camera->Object.Position;
            var lookAt = (Vector3)camera->LookAtVector;
            var upHint = (Vector3)camera->Vector_1;

            var forward = lookAt - pos;
            if (forward.LengthSquared() < 1e-6f)
                return default;
            forward = Vector3.Normalize(forward);

            if (upHint.LengthSquared() < 1e-6f)
                upHint = Vector3.UnitY;
            else
                upHint = Vector3.Normalize(upHint);

            var right = Vector3.Cross(forward, upHint);
            if (right.LengthSquared() < 1e-6f)
                right = Vector3.Cross(forward, Vector3.UnitY);
            if (right.LengthSquared() < 1e-6f)
                right = Vector3.UnitX;
            else
                right = Vector3.Normalize(right);

            var up = Vector3.Normalize(Vector3.Cross(right, forward));
            return new CameraBasis(true, pos, forward, right, up);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "讀取相機資訊失敗");
            return default;
        }
    }

    private void SetZoneKind(HousingZoneKind newKind)
    {
        if (newKind != this.CurrentZoneKind)
        {
            this.entranceDetector.Reset();
        }

        this.CurrentZoneKind = newKind;
        var nowInHousing = newKind != HousingZoneKind.None;
        if (nowInHousing != this.wasInHousing)
        {
            this.wasInHousing = nowInHousing;
            if (!nowInHousing)
            {
                this.markedEntityIds.Clear();
            }

            this.HousingStateChanged?.Invoke(nowInHousing);
        }
    }

    private unsafe HousingZoneKind DetectZoneKind(ushort territoryType)
    {
        if (this.config.AllowAnywhereDebugMode)
            return HousingZoneKind.DebugAnywhere;

        try
        {
            var housingManager = HousingManager.Instance();
            if (housingManager != null)
            {
                if (this.config.IncludeWorkshop && housingManager->IsInWorkshop())
                    return HousingZoneKind.Workshop;

                if (housingManager->IsInside())
                    return HousingZoneKind.Indoor;

                if (this.config.IncludeOutdoorHousing && housingManager->IsOutside())
                    return HousingZoneKind.Outdoor;
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "HousingManager 偵測異常，將改以 TerritoryType 備援判定");
        }

        // Lumina TerritoryType 備援判定（避免切換區域瞬間 HousingManager 尚未就緒）
        var sheet = this.dataManager.GetExcelSheet<TerritoryType>();
        if (sheet != null && sheet.TryGetRow(territoryType, out var row))
        {
            var intendedUse = row.TerritoryIntendedUse.RowId;
            if (intendedUse == TerritoryIntendedUseHousingIndoor)
                return HousingZoneKind.Indoor;

            if (this.config.IncludeOutdoorHousing && intendedUse == TerritoryIntendedUseHousingOutdoor)
                return HousingZoneKind.Outdoor;
        }

        return HousingZoneKind.None;
    }

    private void RefreshPlayers()
    {
        var localPlayer = this.objectTable.LocalPlayer;
        if (localPlayer == null)
        {
            this.players.Clear();
            return;
        }

        this.LocalPlayerPosition = localPlayer.Position;
        this.LocalPlayerEntityId = localPlayer.EntityId;
        var currentTargetId = this.targetManager.Target?.EntityId ?? 0u;

        var activeIds = new HashSet<uint>();
        this.players.Clear();

        foreach (var obj in this.objectTable)
        {
            if (obj is not IPlayerCharacter pc)
                continue;

            var entityId = pc.EntityId;
            if (entityId == 0)
                continue;

            activeIds.Add(entityId);

            var isLocal = entityId == this.LocalPlayerEntityId;
            if (isLocal && !this.config.ShowSelfInList)
                continue;

            var pos = pc.Position;
            var distance = SpatialMath.ComputeDistance(this.LocalPlayerPosition, pos);
            var deltaY = pos.Y - this.LocalPlayerPosition.Y;
            var floorRelation = SpatialMath.ClassifyFloor(deltaY, this.config.FloorThreshold);

            var worldName = pc.HomeWorld.IsValid ? pc.HomeWorld.Value.Name.ToString() : string.Empty;
            var jobAbbr = pc.ClassJob.IsValid ? pc.ClassJob.Value.Abbreviation.ToString() : string.Empty;
            var jobName = pc.ClassJob.IsValid ? pc.ClassJob.Value.Name.ToString() : string.Empty;
            var onlineStatusId = pc.OnlineStatus.RowId;
            var onlineStatusName = pc.OnlineStatus.IsValid ? pc.OnlineStatus.Value.Name.ToString() : string.Empty;

            this.players.Add(new HousePlayerInfo
            {
                EntityId = entityId,
                GameObjectId = pc.GameObjectId,
                Name = pc.Name.TextValue,
                HomeWorld = worldName,
                JobAbbreviation = jobAbbr,
                JobName = jobName,
                Position = pos,
                Rotation = pc.Rotation,
                Distance = distance,
                HeightDelta = deltaY,
                FloorRelation = floorRelation,
                IsLocalPlayer = isLocal,
                IsTarget = entityId == currentTargetId,
                IsMarked = this.markedEntityIds.Contains(entityId),
                OnlineStatusId = onlineStatusId,
                OnlineStatusName = onlineStatusName,
            });
        }

        // 清理已離開房屋或不在視野物件表的標記 ID
        if (this.markedEntityIds.Count > 0)
        {
            this.markedEntityIds.RemoveWhere(id => !activeIds.Contains(id));
        }

        var cooldownSeconds = Math.Clamp(this.config.EnterSoundCooldownSeconds, 0f, 60f);
        var evaluation = this.entranceDetector.Evaluate(
            this.players,
            this.LocalPlayerEntityId,
            DateTimeOffset.UtcNow,
            EntranceWarmupDuration,
            TimeSpan.FromSeconds(cooldownSeconds));

        var zoneAllowsAlert = !this.config.EnterSoundIndoorOnly
            || this.CurrentZoneKind is HousingZoneKind.Indoor or HousingZoneKind.Workshop;

        if (zoneAllowsAlert && evaluation.NewlyEnteredPlayers.Count > 0)
        {
            this.PlayersEntered?.Invoke(evaluation.NewlyEnteredPlayers, evaluation.ShouldPlaySound);
        }
    }

    private void SyncMarkedFlags()
    {
        for (var i = 0; i < this.players.Count; i++)
        {
            var p = this.players[i];
            var marked = this.markedEntityIds.Contains(p.EntityId);
            if (p.IsMarked != marked)
            {
                this.players[i] = new HousePlayerInfo
                {
                    EntityId = p.EntityId,
                    GameObjectId = p.GameObjectId,
                    Name = p.Name,
                    HomeWorld = p.HomeWorld,
                    JobAbbreviation = p.JobAbbreviation,
                    JobName = p.JobName,
                    Position = p.Position,
                    Rotation = p.Rotation,
                    Distance = p.Distance,
                    HeightDelta = p.HeightDelta,
                    FloorRelation = p.FloorRelation,
                    IsLocalPlayer = p.IsLocalPlayer,
                    IsTarget = p.IsTarget,
                    IsMarked = marked,
                    OnlineStatusId = p.OnlineStatusId,
                    OnlineStatusName = p.OnlineStatusName,
                };
            }
        }
    }
}
