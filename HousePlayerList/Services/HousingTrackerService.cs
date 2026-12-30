using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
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

/// <summary>負責偵測房屋區域、維護屋內玩家清單快照、封鎖名單評估與標記狀態。</summary>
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
    private readonly PreBlockListService preBlockService;
    private readonly HousingEvictionService evictionService;

    private readonly HashSet<uint> markedEntityIds = [];
    private readonly HashSet<string> alertedBlockedKeys = new(StringComparer.Ordinal);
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
        Configuration config,
        PreBlockListService preBlockService,
        HousingEvictionService evictionService)
    {
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.targetManager = targetManager;
        this.dataManager = dataManager;
        this.log = log;
        this.config = config;
        this.preBlockService = preBlockService;
        this.evictionService = evictionService;
    }

    public HousingZoneKind CurrentZoneKind { get; private set; } = HousingZoneKind.None;
    public bool IsInActiveZone => this.CurrentZoneKind != HousingZoneKind.None;
    public IReadOnlyList<HousePlayerInfo> Players => this.players;
    public Vector3 LocalPlayerPosition { get; private set; }
    public uint LocalPlayerEntityId { get; private set; }
    public uint LocalPlayerOnlineStatusId { get; private set; }
    public bool IsLocalPlayerAfk => this.LocalPlayerOnlineStatusId == PreBlockMatcher.OnlineStatusAfkId;
    public int MarkedCount => this.markedEntityIds.Count;
    public int BlockedPlayerCount => this.players.Count(p => p.IsBlocked);

    public AutoEvictionGateResult CurrentAutoEvictionGate => PreBlockMatcher.EvaluateAutoEvictionGate(
        this.config.EnableAutoEviction,
        this.CurrentZoneKind,
        this.config.AutoEvictInOutdoorHousing,
        this.config.AutoEvictOnlyWhenAfk,
        this.LocalPlayerOnlineStatusId);

    public AutoEvictionGateResult CurrentAutoBlacklistGate => PreBlockMatcher.EvaluateAutoBlacklistGate(
        this.config.AutoAddPreBlockedToGameBlacklist,
        this.CurrentZoneKind,
        this.config.AutoEvictInOutdoorHousing,
        this.config.AutoEvictOnlyWhenAfk,
        this.LocalPlayerOnlineStatusId);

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
    public event Action<IReadOnlyList<HousePlayerInfo>>? BlockedPlayersDetected;

    public void Update()
    {
        if (!this.clientState.IsLoggedIn)
        {
            this.SetZoneKind(HousingZoneKind.None);
            this.players.Clear();
            this.markedEntityIds.Clear();
            this.alertedBlockedKeys.Clear();
            this.entranceDetector.Reset();
            this.evictionService.ResetZoneSession();
            return;
        }

        var territoryType = this.clientState.TerritoryType;
        if (territoryType != this.lastTerritoryType)
        {
            this.lastTerritoryType = territoryType;
            this.markedEntityIds.Clear();
            this.alertedBlockedKeys.Clear();
            this.entranceDetector.Reset();
            this.evictionService.ResetZoneSession();
        }

        var zoneKind = this.DetectZoneKind(territoryType);
        this.SetZoneKind(zoneKind);

        if (!this.IsInActiveZone)
        {
            this.players.Clear();
            this.evictionService.Update(allowEvictionQueue: false, allowBlacklistQueue: false);
            return;
        }

        this.RefreshPlayers();

        var allowEvictionQueue = this.CurrentZoneKind is HousingZoneKind.Indoor or HousingZoneKind.Outdoor;
        this.evictionService.Update(allowEvictionQueue: allowEvictionQueue, allowBlacklistQueue: true);
    }

    public bool IsMarked(uint entityId) => this.markedEntityIds.Contains(entityId);

    public bool ShouldRenderMarker(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer)
            return false;

        if (player.IsBlocked && this.config.AutoMarkBlockedPlayers)
            return true;

        return this.config.MarkAllByDefault || this.markedEntityIds.Contains(player.EntityId);
    }

    public void ToggleMark(uint entityId)
    {
        if (!PlayerObjectFilter.IsValidNetworkedEntityId(entityId) || entityId == this.LocalPlayerEntityId)
            return;

        if (!this.markedEntityIds.Add(entityId))
        {
            this.markedEntityIds.Remove(entityId);
        }

        this.SyncMarkedFlags();
    }

    public void SetMark(uint entityId, bool marked)
    {
        if (!PlayerObjectFilter.IsValidNetworkedEntityId(entityId) || entityId == this.LocalPlayerEntityId)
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
            if (!player.IsLocalPlayer && PlayerObjectFilter.IsValidNetworkedEntityId(player.EntityId))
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
        if (!PlayerObjectFilter.IsValidNetworkedEntityId(entityId))
            return false;

        foreach (var obj in this.objectTable.PlayerObjects)
        {
            if (obj is IPlayerCharacter pc
                && PlayerObjectFilter.IsNetworkedCharacterSlot(pc.ObjectIndex)
                && pc.EntityId == entityId)
            {
                this.targetManager.Target = pc;
                return true;
            }
        }

        return false;
    }

    public HousePlayerInfo? FindPlayerByName(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return null;

        var trimmed = query.Trim();
        return this.players.FirstOrDefault(p =>
                   !p.IsLocalPlayer && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase))
               ?? this.players.FirstOrDefault(p =>
                   !p.IsLocalPlayer && p.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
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
            this.alertedBlockedKeys.Clear();
            this.evictionService.ResetZoneSession();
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
        if (localPlayer == null || !PlayerObjectFilter.IsValidNetworkedEntityId(localPlayer.EntityId))
        {
            this.players.Clear();
            this.LocalPlayerOnlineStatusId = 0;
            return;
        }

        this.LocalPlayerPosition = localPlayer.Position;
        this.LocalPlayerEntityId = localPlayer.EntityId;
        this.LocalPlayerOnlineStatusId = localPlayer.OnlineStatus.RowId;
        var currentTargetId = this.targetManager.Target?.EntityId ?? 0u;
        var autoEvictGate = this.CurrentAutoEvictionGate;
        var autoBlacklistGate = this.CurrentAutoBlacklistGate;

        var activeIds = new HashSet<uint>();
        var currentBlockedKeys = new HashSet<string>(StringComparer.Ordinal);
        List<HousePlayerInfo>? newlyDetectedBlocked = null;
        this.players.Clear();

        foreach (var obj in this.objectTable.PlayerObjects)
        {
            if (obj is not IPlayerCharacter pc)
                continue;

            var entityId = pc.EntityId;
            var name = pc.Name.TextValue;
            if (!PlayerObjectFilter.IsTrackablePlayer(pc.ObjectIndex, entityId, name))
                continue;

            if (!activeIds.Add(entityId))
                continue;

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

            var (accountId, contentId) = ReadCharacterIds(pc);
            var blockMatch = isLocal
                ? BlockMatchInfo.None
                : this.preBlockService.EvaluatePlayer(name, worldName, accountId, contentId);

            var info = new HousePlayerInfo
            {
                EntityId = entityId,
                GameObjectId = pc.GameObjectId,
                Name = name,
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
                AccountId = accountId,
                ContentId = contentId,
                BlockMatch = blockMatch,
            };

            if (info.IsBlocked && !isLocal)
            {
                var trackKey = PreBlockMatcher.BuildPlayerTrackKey(contentId, name, worldName);
                currentBlockedKeys.Add(trackKey);

                if (this.alertedBlockedKeys.Add(trackKey))
                {
                    newlyDetectedBlocked ??= [];
                    newlyDetectedBlocked.Add(info);
                }

                // 若同時啟用自動加黑名單與自動驅離，先排入黑名單再排入驅離
                if (autoBlacklistGate == AutoEvictionGateResult.Allowed
                    && info.BlockMatch.IsCustomPreBlocked
                    && !info.BlockMatch.IsGameBlacklisted)
                {
                    this.evictionService.EnqueueAutoBlacklist(info);
                }

                if (autoEvictGate == AutoEvictionGateResult.Allowed)
                {
                    this.evictionService.EnqueueAutoEviction(info);
                }

                var evictStatus = this.evictionService.GetPlayerStatus(info, autoEvictGate);
                var blacklistStatus = this.evictionService.GetPlayerBlacklistStatus(info, autoBlacklistGate);
                info = CloneWith(info, info.IsMarked, evictStatus, blacklistStatus);
            }
            else if (!isLocal)
            {
                var blacklistStatus = this.evictionService.GetPlayerBlacklistStatus(info, autoBlacklistGate);
                if (blacklistStatus != GameBlacklistActionStatus.None)
                {
                    info = CloneWith(info, info.IsMarked, info.EvictionStatus, blacklistStatus);
                }
            }

            this.players.Add(info);
        }

        // 同步本場已提示封鎖鍵值，讓離屋後再次進屋的封鎖對象可重新觸發警示
        this.alertedBlockedKeys.IntersectWith(currentBlockedKeys);

        // 清理已離開房屋或不在視野物件表的標記 ID
        if (this.markedEntityIds.Count > 0)
        {
            this.markedEntityIds.RemoveWhere(id => !activeIds.Contains(id));
        }

        if (newlyDetectedBlocked != null && newlyDetectedBlocked.Count > 0)
        {
            this.BlockedPlayersDetected?.Invoke(newlyDetectedBlocked);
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

    private static unsafe (ulong AccountId, ulong ContentId) ReadCharacterIds(IPlayerCharacter pc)
    {
        if (pc.Address == nint.Zero)
            return (0, 0);

        var character = (Character*)pc.Address;
        return (character->AccountId, character->ContentId);
    }

    private void SyncMarkedFlags()
    {
        for (var i = 0; i < this.players.Count; i++)
        {
            var p = this.players[i];
            var marked = this.markedEntityIds.Contains(p.EntityId);
            if (p.IsMarked != marked)
            {
                this.players[i] = CloneWith(p, marked, p.EvictionStatus, p.BlacklistActionStatus);
            }
        }
    }

    private static HousePlayerInfo CloneWith(
        HousePlayerInfo p,
        bool isMarked,
        EvictionStatus evictionStatus,
        GameBlacklistActionStatus blacklistActionStatus) => new()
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
        IsMarked = isMarked,
        OnlineStatusId = p.OnlineStatusId,
        OnlineStatusName = p.OnlineStatusName,
        AccountId = p.AccountId,
        ContentId = p.ContentId,
        BlockMatch = p.BlockMatch,
        EvictionStatus = evictionStatus,
        BlacklistActionStatus = blacklistActionStatus,
    };
}
