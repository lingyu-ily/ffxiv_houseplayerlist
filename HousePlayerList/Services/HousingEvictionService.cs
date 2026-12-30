using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HousePlayerList.Core;
using HousePlayerList.Models;
using ValueType = FFXIVClientStructs.FFXIV.Component.GUI.ValueType;

namespace HousePlayerList.Services;

/// <summary>單次驅離動作結果事件資料。</summary>
public readonly record struct EvictionResultInfo(
    string PlayerName,
    string HomeWorld,
    bool IsManual,
    EvictionStatus FinalStatus,
    string Message);

/// <summary>單次加入遊戲黑名單動作結果事件資料。</summary>
public readonly record struct GameBlacklistActionResultInfo(
    string PlayerName,
    string HomeWorld,
    bool IsManual,
    GameBlacklistActionStatus FinalStatus,
    string Message);

/// <summary>
/// 透過 FFXIV 7.0+ 官方右鍵選單以單一非同步逐幀狀態機安全執行：
/// 1) 加入遊戲內建黑名單（優先執行，避免先驅離導致目標離開視野）
/// 2) 房屋訪客驅離（「房屋與庭院入侵者管理」→「加入禁止進入名單」）
/// </summary>
public sealed class HousingEvictionService
{
    private enum ContextActionKind
    {
        EvictFromHouse = 0,
        AddToGameBlacklist = 1,
    }

    private enum EvictionStep
    {
        Idle = 0,
        WaitingMainMenu = 1,
        WaitingSubMenu = 2,
        WaitingConfirmDialog = 3,
    }

    private sealed class ContextActionRequest
    {
        public required ContextActionKind ActionKind { get; init; }
        public required string TrackKey { get; init; }
        public required uint EntityId { get; init; }
        public required ulong AccountId { get; init; }
        public required ulong ContentId { get; init; }
        public required string PlayerName { get; init; }
        public required string HomeWorld { get; init; }
        public required bool IsManual { get; init; }
    }

    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(1.8);
    private static readonly TimeSpan PostAttemptPause = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan PostBlacklistPause = TimeSpan.FromMilliseconds(500);

    private readonly IGameGui gameGui;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly GameBlacklistService gameBlacklistService;

    // 雙佇列：黑名單永遠優先於驅離，避免先驅離把玩家傳出房屋導致無法加入黑名單
    private readonly Queue<ContextActionRequest> blacklistQueue = new();
    private readonly HashSet<string> blacklistQueuedTrackKeys = new(StringComparer.Ordinal);
    private readonly Queue<ContextActionRequest> evictionQueue = new();
    private readonly HashSet<string> evictionQueuedTrackKeys = new(StringComparer.Ordinal);

    // 驅離追蹤狀態
    private readonly Dictionary<string, DateTimeOffset> cooldownUntilByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> failureCountByKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> skippedNoPermissionKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EvictionStatus> lastKnownStatusByKey = new(StringComparer.Ordinal);

    // 遊戲黑名單追蹤狀態
    private readonly Dictionary<string, DateTimeOffset> blacklistCooldownUntilByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> blacklistFailureCountByKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> blacklistSkippedUnavailableKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameBlacklistActionStatus> lastKnownBlacklistStatusByKey = new(StringComparer.Ordinal);

    // 共同手動略過鍵值
    private readonly HashSet<string> manuallySkippedKeys = new(StringComparer.Ordinal);

    private EvictionStep currentStep = EvictionStep.Idle;
    private ContextActionRequest? activeRequest;
    private DateTimeOffset stepStartedAtUtc;
    private DateTimeOffset nextDispatchAfterUtc = DateTimeOffset.MinValue;
    private bool openedContextMenuByUs;
    private byte lastCapturedMenuIndex = byte.MaxValue;

    private IReadOnlyList<ContextMenuEntrySnapshot> lastMainMenuSnapshot = [];
    private IReadOnlyList<ContextMenuEntrySnapshot> lastSubMenuSnapshot = [];
    private DateTimeOffset? lastMenuCapturedAtUtc;

    public HousingEvictionService(
        IGameGui gameGui,
        IObjectTable objectTable,
        IPluginLog log,
        Configuration config,
        GameBlacklistService gameBlacklistService)
    {
        this.gameGui = gameGui;
        this.objectTable = objectTable;
        this.log = log;
        this.config = config;
        this.gameBlacklistService = gameBlacklistService;
    }

    public bool IsBusy => this.currentStep != EvictionStep.Idle;
    public int PendingQueueCount => this.blacklistQueue.Count + this.evictionQueue.Count;
    public IReadOnlyList<ContextMenuEntrySnapshot> LastMainMenuSnapshot => this.lastMainMenuSnapshot;
    public IReadOnlyList<ContextMenuEntrySnapshot> LastSubMenuSnapshot => this.lastSubMenuSnapshot;
    public DateTimeOffset? LastMenuCapturedAtUtc => this.lastMenuCapturedAtUtc;

    public event Action<EvictionResultInfo>? EvictionFinished;
    public event Action<GameBlacklistActionResultInfo>? GameBlacklistFinished;

    /// <summary>離開房屋或切換區域時重置本場停留期間的佇列、略過與重試紀錄。</summary>
    public void ResetZoneSession()
    {
        this.AbortActiveIfAny(closeMenu: false);
        this.blacklistQueue.Clear();
        this.blacklistQueuedTrackKeys.Clear();
        this.evictionQueue.Clear();
        this.evictionQueuedTrackKeys.Clear();
        this.cooldownUntilByKey.Clear();
        this.failureCountByKey.Clear();
        this.skippedNoPermissionKeys.Clear();
        this.lastKnownStatusByKey.Clear();
        this.blacklistCooldownUntilByKey.Clear();
        this.blacklistFailureCountByKey.Clear();
        this.blacklistSkippedUnavailableKeys.Clear();
        this.lastKnownBlacklistStatusByKey.Clear();
        this.manuallySkippedKeys.Clear();
    }

    /// <summary>將本場停留中的指定玩家標記為「本次略過」，不再自動驅離或自動加入遊戲黑名單。</summary>
    public void MarkManuallySkipped(HousePlayerInfo player)
    {
        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        this.manuallySkippedKeys.Add(key);
        this.lastKnownStatusByKey[key] = EvictionStatus.SkippedManually;
        this.lastKnownBlacklistStatusByKey[key] = GameBlacklistActionStatus.SkippedManually;
    }

    /// <summary>解除某位玩家的「本次略過」與失敗鎖定，允許重新嘗試驅離與加入遊戲黑名單。</summary>
    public void ClearSkipForPlayer(HousePlayerInfo player)
    {
        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        this.manuallySkippedKeys.Remove(key);
        this.skippedNoPermissionKeys.Remove(key);
        this.failureCountByKey.Remove(key);
        this.cooldownUntilByKey.Remove(key);
        this.lastKnownStatusByKey.Remove(key);

        this.blacklistSkippedUnavailableKeys.Remove(key);
        this.blacklistFailureCountByKey.Remove(key);
        this.blacklistCooldownUntilByKey.Remove(key);
        this.lastKnownBlacklistStatusByKey.Remove(key);
    }

    /// <summary>查詢單一玩家目前的驅離狀態（供主視窗 UI 呈現）。</summary>
    public EvictionStatus GetPlayerStatus(HousePlayerInfo player, AutoEvictionGateResult currentGate)
    {
        if (!player.IsBlocked || player.IsLocalPlayer)
            return EvictionStatus.None;

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);

        if (this.activeRequest is { ActionKind: ContextActionKind.EvictFromHouse }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return EvictionStatus.InProgress;
        }

        if (this.evictionQueuedTrackKeys.Contains(key))
            return EvictionStatus.Queued;

        if (this.manuallySkippedKeys.Contains(key))
            return EvictionStatus.SkippedManually;

        if (this.skippedNoPermissionKeys.Contains(key))
            return EvictionStatus.SkippedNoPermission;

        if (this.cooldownUntilByKey.TryGetValue(key, out var until) && DateTimeOffset.UtcNow < until)
        {
            return this.lastKnownStatusByKey.TryGetValue(key, out var st) && st is EvictionStatus.Succeeded or EvictionStatus.AwaitingManualConfirm
                ? st
                : EvictionStatus.CoolingDown;
        }

        if (currentGate == AutoEvictionGateResult.NotAfk)
            return EvictionStatus.WaitingForAfk;

        return this.lastKnownStatusByKey.TryGetValue(key, out var last) ? last : EvictionStatus.None;
    }

    /// <summary>查詢單一玩家目前同步加入遊戲黑名單的狀態（供主視窗 UI 呈現）。</summary>
    public GameBlacklistActionStatus GetPlayerBlacklistStatus(HousePlayerInfo player, AutoEvictionGateResult currentGate)
    {
        if (player.IsLocalPlayer)
            return GameBlacklistActionStatus.None;

        if (this.IsAlreadyInGameBlacklist(player.BlockMatch, player.AccountId, player.ContentId))
            return GameBlacklistActionStatus.AlreadyBlacklisted;

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);

        if (this.activeRequest is { ActionKind: ContextActionKind.AddToGameBlacklist }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return GameBlacklistActionStatus.InProgress;
        }

        if (this.blacklistQueuedTrackKeys.Contains(key))
            return GameBlacklistActionStatus.Queued;

        if (this.manuallySkippedKeys.Contains(key))
            return GameBlacklistActionStatus.SkippedManually;

        if (this.blacklistSkippedUnavailableKeys.Contains(key))
            return GameBlacklistActionStatus.SkippedUnavailable;

        if (this.blacklistCooldownUntilByKey.TryGetValue(key, out var until) && DateTimeOffset.UtcNow < until)
        {
            return this.lastKnownBlacklistStatusByKey.TryGetValue(key, out var st)
                   && st is GameBlacklistActionStatus.Succeeded or GameBlacklistActionStatus.AwaitingManualConfirm
                ? st
                : GameBlacklistActionStatus.CoolingDown;
        }

        if (player.BlockMatch.IsCustomPreBlocked && currentGate == AutoEvictionGateResult.NotAfk)
            return GameBlacklistActionStatus.WaitingForAfk;

        return this.lastKnownBlacklistStatusByKey.TryGetValue(key, out var last)
            ? last
            : GameBlacklistActionStatus.None;
    }

    /// <summary>嘗試將自訂預先封鎖名單玩家排入自動加入遊戲黑名單佇列。</summary>
    public bool EnqueueAutoBlacklist(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer
            || !PlayerObjectFilter.IsValidNetworkedEntityId(player.EntityId)
            || !player.BlockMatch.IsCustomPreBlocked)
        {
            return false;
        }

        if (this.IsAlreadyInGameBlacklist(player.BlockMatch, player.AccountId, player.ContentId))
            return false;

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        if (this.manuallySkippedKeys.Contains(key) || this.blacklistSkippedUnavailableKeys.Contains(key))
            return false;

        if (this.activeRequest is { ActionKind: ContextActionKind.AddToGameBlacklist }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return false;
        }

        if (this.blacklistQueuedTrackKeys.Contains(key))
            return false;

        var now = DateTimeOffset.UtcNow;
        if (this.blacklistCooldownUntilByKey.TryGetValue(key, out var until) && now < until)
            return false;

        var maxRetries = Math.Clamp(this.config.AutoEvictMaxRetriesPerVisit, 1, 10);
        if (this.blacklistFailureCountByKey.TryGetValue(key, out var failures) && failures >= maxRetries)
        {
            this.blacklistSkippedUnavailableKeys.Add(key);
            this.lastKnownBlacklistStatusByKey[key] = GameBlacklistActionStatus.SkippedUnavailable;
            return false;
        }

        if (this.gameBlacklistService.IsBlacklistFull(out var count, out var maxCount))
        {
            this.blacklistSkippedUnavailableKeys.Add(key);
            this.lastKnownBlacklistStatusByKey[key] = GameBlacklistActionStatus.SkippedUnavailable;
            this.GameBlacklistFinished?.Invoke(new GameBlacklistActionResultInfo(
                player.Name,
                player.HomeWorld,
                IsManual: false,
                GameBlacklistActionStatus.SkippedUnavailable,
                $"遊戲內建黑名單已滿（{count}/{maxCount}），無法自動將 {player.Name} 加入遊戲黑名單。"));
            return false;
        }

        this.EnqueueInternal(ContextActionKind.AddToGameBlacklist, key, player, isManual: false);
        return true;
    }

    /// <summary>手動立即觸發將指定玩家加入遊戲內建黑名單（略過自動冷卻與 AFK 限制）。</summary>
    public bool EnqueueManualBlacklist(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer || !PlayerObjectFilter.IsValidNetworkedEntityId(player.EntityId))
            return false;

        if (this.IsAlreadyInGameBlacklist(player.BlockMatch, player.AccountId, player.ContentId))
            return false;

        if (this.gameBlacklistService.IsBlacklistFull(out var count, out var maxCount))
        {
            this.GameBlacklistFinished?.Invoke(new GameBlacklistActionResultInfo(
                player.Name,
                player.HomeWorld,
                IsManual: true,
                GameBlacklistActionStatus.SkippedUnavailable,
                $"遊戲內建黑名單已滿（{count}/{maxCount}），無法將 {player.Name} 加入遊戲黑名單。"));
            return false;
        }

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        this.manuallySkippedKeys.Remove(key);
        this.blacklistSkippedUnavailableKeys.Remove(key);
        this.blacklistFailureCountByKey.Remove(key);
        this.blacklistCooldownUntilByKey.Remove(key);

        if (this.activeRequest is { ActionKind: ContextActionKind.AddToGameBlacklist }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return false;
        }

        if (this.blacklistQueuedTrackKeys.Contains(key))
            return false;

        this.EnqueueInternal(ContextActionKind.AddToGameBlacklist, key, player, isManual: true);
        return true;
    }

    /// <summary>嘗試將封鎖名單玩家排入自動驅離佇列（套用冷卻、略過與失敗上限保護）。</summary>
    public bool EnqueueAutoEviction(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer || !PlayerObjectFilter.IsValidNetworkedEntityId(player.EntityId) || !player.IsBlocked)
            return false;

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        if (this.manuallySkippedKeys.Contains(key) || this.skippedNoPermissionKeys.Contains(key))
            return false;

        if (this.activeRequest is { ActionKind: ContextActionKind.EvictFromHouse }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return false;
        }

        if (this.evictionQueuedTrackKeys.Contains(key))
            return false;

        var now = DateTimeOffset.UtcNow;
        if (this.cooldownUntilByKey.TryGetValue(key, out var until) && now < until)
            return false;

        var maxRetries = Math.Clamp(this.config.AutoEvictMaxRetriesPerVisit, 1, 10);
        if (this.failureCountByKey.TryGetValue(key, out var failures) && failures >= maxRetries)
        {
            this.skippedNoPermissionKeys.Add(key);
            this.lastKnownStatusByKey[key] = EvictionStatus.SkippedNoPermission;
            return false;
        }

        this.EnqueueInternal(ContextActionKind.EvictFromHouse, key, player, isManual: false);
        return true;
    }

    /// <summary>手動立即觸發驅離指定玩家（略過自動冷卻與 AFK 限制，由使用者主動要求）。</summary>
    public bool EnqueueManualEviction(HousePlayerInfo player)
    {
        if (player.IsLocalPlayer || !PlayerObjectFilter.IsValidNetworkedEntityId(player.EntityId))
            return false;

        var key = PreBlockMatcher.BuildPlayerTrackKey(player.ContentId, player.Name, player.HomeWorld);
        this.manuallySkippedKeys.Remove(key);
        this.skippedNoPermissionKeys.Remove(key);
        this.failureCountByKey.Remove(key);
        this.cooldownUntilByKey.Remove(key);

        if (this.activeRequest is { ActionKind: ContextActionKind.EvictFromHouse }
            && string.Equals(this.activeRequest.TrackKey, key, StringComparison.Ordinal))
        {
            return false;
        }

        if (this.evictionQueuedTrackKeys.Contains(key))
            return false;

        this.EnqueueInternal(ContextActionKind.EvictFromHouse, key, player, isManual: true);
        return true;
    }

    /// <summary>每幀於 IFramework.Update 呼叫，推進右鍵選單狀態機並被動紀錄診斷快照。</summary>
    public void Update(bool allowEvictionQueue, bool allowBlacklistQueue)
    {
        this.CaptureOpenContextMenuForDiagnostics();

        if (!allowEvictionQueue && !allowBlacklistQueue)
        {
            if (this.currentStep != EvictionStep.Idle)
            {
                this.AbortActiveIfAny(closeMenu: true);
            }

            return;
        }

        if (this.activeRequest != null)
        {
            var activeAllowed = this.activeRequest.ActionKind == ContextActionKind.AddToGameBlacklist
                ? allowBlacklistQueue
                : allowEvictionQueue;
            if (!activeAllowed)
            {
                this.AbortActiveIfAny(closeMenu: true);
                return;
            }
        }

        var now = DateTimeOffset.UtcNow;
        if (this.currentStep == EvictionStep.Idle)
        {
            if (now < this.nextDispatchAfterUtc)
                return;

            var hasBlacklistWork = allowBlacklistQueue && this.blacklistQueue.Count > 0;
            var hasEvictionWork = allowEvictionQueue && this.evictionQueue.Count > 0;
            if (!hasBlacklistWork && !hasEvictionWork)
                return;

            // 防搶佔：使用者目前正開著右鍵選單或確認視窗時不啟動新流程
            if (this.IsAnyBlockingGameUiOpen())
                return;

            if (hasBlacklistWork)
                this.StartNextBlacklistRequest(now);
            else if (hasEvictionWork)
                this.StartNextEvictionRequest(now);

            return;
        }

        if (this.activeRequest == null)
        {
            this.ResetToIdle(now, PostAttemptPause);
            return;
        }

        if ((now - this.stepStartedAtUtc) > StepTimeout)
        {
            var actionLabel = this.activeRequest.ActionKind == ContextActionKind.AddToGameBlacklist
                ? "加入遊戲黑名單"
                : "驅離";
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: false,
                reason: $"{actionLabel} {this.activeRequest.PlayerName} 逾時（步驟：{this.currentStep}），已安全中止。");
            return;
        }

        switch (this.currentStep)
        {
            case EvictionStep.WaitingMainMenu:
                this.StepHandleMainMenu(now);
                break;

            case EvictionStep.WaitingSubMenu:
                this.StepHandleSubMenu(now);
                break;

            case EvictionStep.WaitingConfirmDialog:
                this.StepHandleConfirmDialog(now);
                break;
        }
    }

    private void EnqueueInternal(ContextActionKind kind, string key, HousePlayerInfo player, bool isManual)
    {
        var req = new ContextActionRequest
        {
            ActionKind = kind,
            TrackKey = key,
            EntityId = player.EntityId,
            AccountId = player.AccountId,
            ContentId = player.ContentId,
            PlayerName = player.Name,
            HomeWorld = player.HomeWorld,
            IsManual = isManual,
        };

        if (kind == ContextActionKind.AddToGameBlacklist)
        {
            this.blacklistQueuedTrackKeys.Add(key);
            this.lastKnownBlacklistStatusByKey[key] = GameBlacklistActionStatus.Queued;
            this.blacklistQueue.Enqueue(req);
        }
        else
        {
            this.evictionQueuedTrackKeys.Add(key);
            this.lastKnownStatusByKey[key] = EvictionStatus.Queued;
            this.evictionQueue.Enqueue(req);
        }
    }

    private void StartNextBlacklistRequest(DateTimeOffset now)
    {
        var req = this.blacklistQueue.Dequeue();
        this.blacklistQueuedTrackKeys.Remove(req.TrackKey);

        // 執行前再次確認是否已在遊戲黑名單（例如稍早剛封鎖同帳號的另一隻分身）
        if (this.gameBlacklistService.CheckPlayer(req.AccountId, req.ContentId) != BlockMatchSource.None)
        {
            this.lastKnownBlacklistStatusByKey[req.TrackKey] = GameBlacklistActionStatus.AlreadyBlacklisted;
            return;
        }

        if (this.gameBlacklistService.IsBlacklistFull(out var count, out var maxCount))
        {
            this.CompleteRequestFailureDirect(
                req,
                now,
                permanentSkip: true,
                $"遊戲內建黑名單已滿（{count}/{maxCount}），無法將 {req.PlayerName} 加入遊戲黑名單。");
            return;
        }

        this.StartContextMenuRequest(req, now);
    }

    private void StartNextEvictionRequest(DateTimeOffset now)
    {
        var req = this.evictionQueue.Dequeue();
        this.evictionQueuedTrackKeys.Remove(req.TrackKey);
        this.StartContextMenuRequest(req, now);
    }

    private unsafe void StartContextMenuRequest(ContextActionRequest req, DateTimeOffset now)
    {
        var targetPc = this.FindPlayerByEntityId(req.EntityId);
        if (targetPc == null)
        {
            if (req.ActionKind == ContextActionKind.AddToGameBlacklist)
                this.lastKnownBlacklistStatusByKey[req.TrackKey] = GameBlacklistActionStatus.None;
            else
                this.lastKnownStatusByKey[req.TrackKey] = EvictionStatus.None;
            return;
        }

        try
        {
            var agentHud = AgentHUD.Instance();
            if (agentHud == null)
            {
                this.CompleteRequestFailureDirect(req, now, permanentSkip: false, "無法取得 AgentHUD 執行個體。");
                return;
            }

            this.activeRequest = req;
            if (req.ActionKind == ContextActionKind.AddToGameBlacklist)
                this.lastKnownBlacklistStatusByKey[req.TrackKey] = GameBlacklistActionStatus.InProgress;
            else
                this.lastKnownStatusByKey[req.TrackKey] = EvictionStatus.InProgress;

            this.openedContextMenuByUs = true;
            this.currentStep = EvictionStep.WaitingMainMenu;
            this.stepStartedAtUtc = now;

            agentHud->OpenContextMenuFromTarget((GameObject*)targetPc.Address);
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "開啟目標右鍵選單失敗：{PlayerName}", req.PlayerName);
            this.CompleteActiveWithFailure(now, permanentSkip: false, $"開啟 {req.PlayerName} 右鍵選單失敗：{ex.Message}");
        }
    }

    private unsafe void StepHandleMainMenu(DateTimeOffset now)
    {
        var agentContext = AgentContext.Instance();
        if (agentContext == null || !agentContext->IsAddonShown())
            return;

        if (agentContext->ContextMenuIndex != 0)
            return;

        var addon = this.GetActiveContextMenuAddon(agentContext);
        if (addon == null || !addon->AtkUnitBase.IsReady)
            return;

        var entries = this.ReadMenuEntries(agentContext->CurrentContextMenu);
        if (entries.Count == 0)
            return;

        this.lastMainMenuSnapshot = entries;
        this.lastMenuCapturedAtUtc = now;

        var req = this.activeRequest!;
        if (req.ActionKind == ContextActionKind.AddToGameBlacklist)
        {
            var match = ContextMenuMatcher.FindMainBlacklistMenu(entries, this.config.CustomBlacklistMainMenuKeywords);
            if (match.Status == ContextMenuMatchStatus.DisabledNoPermission)
            {
                this.CompleteActiveWithFailure(
                    now,
                    permanentSkip: true,
                    reason: $"無法將 {req.PlayerName} 加入遊戲黑名單：選單項目「{match.MatchedLabel}」目前停用（可能已在黑名單、互為好友或黑名單已滿）。");
                return;
            }

            if (match.Status != ContextMenuMatchStatus.Found)
            {
                this.CompleteActiveWithFailure(
                    now,
                    permanentSkip: true,
                    reason: $"在 {req.PlayerName} 的右鍵選單找不到加入遊戲黑名單選項（可能已在黑名單、互為好友，或需以 /hpl block dump 校對繁中選單關鍵字）。");
                return;
            }

            try
            {
                addon->OnMenuSelected(match.Index, 0);
                if (match.IsSubMenu)
                {
                    this.currentStep = EvictionStep.WaitingSubMenu;
                }
                else
                {
                    this.openedContextMenuByUs = false;
                    this.currentStep = EvictionStep.WaitingConfirmDialog;
                }

                this.stepStartedAtUtc = now;
            }
            catch (Exception ex)
            {
                this.log.Warning(ex, "觸發黑名單主右鍵選單項目失敗 (index={Index})", match.Index);
                this.CompleteActiveWithFailure(now, permanentSkip: false, $"點擊黑名單主選單項目失敗：{ex.Message}");
            }

            return;
        }

        // 房屋驅離主選單流程
        var evictMatch = ContextMenuMatcher.FindMainEvictMenu(entries, this.config.CustomEvictMainMenuKeywords);
        if (evictMatch.Status == ContextMenuMatchStatus.DisabledNoPermission)
        {
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: true,
                reason: $"無法驅離 {req.PlayerName}：選單項目「{evictMatch.MatchedLabel}」目前停用（可能無房屋權限，或對方為房主／部隊成員／室友）。");
            return;
        }

        if (evictMatch.Status != ContextMenuMatchStatus.Found)
        {
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: true,
                reason: $"在 {req.PlayerName} 的右鍵選單找不到驅離子選單（可能無房屋強制請離權限，或需以 /hpl block dump 校對繁中選單關鍵字）。");
            return;
        }

        try
        {
            addon->OnMenuSelected(evictMatch.Index, 0);
            this.currentStep = EvictionStep.WaitingSubMenu;
            this.stepStartedAtUtc = now;
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "觸發主右鍵選單項目失敗 (index={Index})", evictMatch.Index);
            this.CompleteActiveWithFailure(now, permanentSkip: false, $"點擊主選單項目失敗：{ex.Message}");
        }
    }

    private unsafe void StepHandleSubMenu(DateTimeOffset now)
    {
        var agentContext = AgentContext.Instance();
        if (agentContext == null || !agentContext->IsAddonShown())
            return;

        if (agentContext->ContextMenuIndex != 1)
            return;

        var addon = this.GetActiveContextMenuAddon(agentContext);
        if (addon == null || !addon->AtkUnitBase.IsReady)
            return;

        var entries = this.ReadMenuEntries(agentContext->CurrentContextMenu);
        if (entries.Count == 0)
            return;

        this.lastSubMenuSnapshot = entries;
        this.lastMenuCapturedAtUtc = now;

        var req = this.activeRequest!;
        if (req.ActionKind == ContextActionKind.AddToGameBlacklist)
        {
            var match = ContextMenuMatcher.FindSubBlacklistMenu(entries, this.config.CustomBlacklistSubMenuKeywords);
            if (match.Status == ContextMenuMatchStatus.DisabledNoPermission)
            {
                this.CompleteActiveWithFailure(
                    now,
                    permanentSkip: true,
                    reason: $"無法將 {req.PlayerName} 加入遊戲黑名單：子選單項目「{match.MatchedLabel}」目前停用（可能已在黑名單、互為好友或黑名單已滿）。");
                return;
            }

            if (match.Status != ContextMenuMatchStatus.Found)
            {
                this.CompleteActiveWithFailure(
                    now,
                    permanentSkip: false,
                    reason: "在子選單找不到加入遊戲黑名單選項（請用 /hpl block dump 檢查繁中選單字串）。");
                return;
            }

            try
            {
                addon->OnMenuSelected(match.Index, 0);
                this.openedContextMenuByUs = false;
                this.currentStep = EvictionStep.WaitingConfirmDialog;
                this.stepStartedAtUtc = now;
            }
            catch (Exception ex)
            {
                this.log.Warning(ex, "觸發黑名單子選單項目失敗 (index={Index})", match.Index);
                this.CompleteActiveWithFailure(now, permanentSkip: false, $"點擊黑名單子選單項目失敗：{ex.Message}");
            }

            return;
        }

        // 房屋驅離子選單流程
        var evictSubMatch = ContextMenuMatcher.FindSubEvictMenu(entries, this.config.CustomEvictSubMenuKeywords);
        if (evictSubMatch.Status == ContextMenuMatchStatus.DisabledNoPermission)
        {
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: true,
                reason: $"無法驅離 {req.PlayerName}：子選單項目「{evictSubMatch.MatchedLabel}」目前停用。");
            return;
        }

        if (evictSubMatch.Status != ContextMenuMatchStatus.Found)
        {
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: false,
                reason: "在子選單找不到禁止進入／驅離選項（請用 /hpl block dump 檢查繁中選單字串）。");
            return;
        }

        try
        {
            addon->OnMenuSelected(evictSubMatch.Index, 0);
            this.openedContextMenuByUs = false;
            this.currentStep = EvictionStep.WaitingConfirmDialog;
            this.stepStartedAtUtc = now;
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "觸發子選單項目失敗 (index={Index})", evictSubMatch.Index);
            this.CompleteActiveWithFailure(now, permanentSkip: false, $"點擊子選單項目失敗：{ex.Message}");
        }
    }

    private unsafe void StepHandleConfirmDialog(DateTimeOffset now)
    {
        var yesNo = this.gameGui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (yesNo == null || !yesNo->AtkUnitBase.IsReady || !yesNo->AtkUnitBase.IsVisible)
            return;

        var promptText = yesNo->PromptText != null
            ? yesNo->PromptText->NodeText.ToString()
            : string.Empty;

        var req = this.activeRequest!;
        var isBlacklistAction = req.ActionKind == ContextActionKind.AddToGameBlacklist;

        var promptValid = isBlacklistAction
            ? ContextMenuMatcher.ValidateBlacklistYesNoPrompt(promptText, req.PlayerName)
            : ContextMenuMatcher.ValidateYesNoPrompt(promptText, req.PlayerName);

        if (!promptValid)
        {
            // 防誤點：確認視窗文字未通過驗證，安全中止且絕不代點「是」
            this.CompleteActiveWithFailure(
                now,
                permanentSkip: false,
                reason: isBlacklistAction
                    ? $"偵測到確認視窗但內容未符合 {req.PlayerName} 的加入遊戲黑名單提示，為避免誤點已安全中止。"
                    : $"偵測到確認視窗但內容未包含 {req.PlayerName}，為避免誤點已安全中止。");
            return;
        }

        var cooldown = TimeSpan.FromSeconds(Math.Clamp(this.config.AutoEvictCooldownSeconds, 3f, 300f));
        var displayTarget = string.IsNullOrEmpty(req.HomeWorld) ? req.PlayerName : $"{req.PlayerName}@{req.HomeWorld}";

        if (this.config.AutoEvictRequireManualConfirm && !req.IsManual)
        {
            if (isBlacklistAction)
            {
                this.blacklistCooldownUntilByKey[req.TrackKey] = now + cooldown;
                this.blacklistFailureCountByKey.Remove(req.TrackKey);
                this.lastKnownBlacklistStatusByKey[req.TrackKey] = GameBlacklistActionStatus.AwaitingManualConfirm;
                this.ResetToIdle(now, PostBlacklistPause);
                this.GameBlacklistFinished?.Invoke(new GameBlacklistActionResultInfo(
                    req.PlayerName,
                    req.HomeWorld,
                    req.IsManual,
                    GameBlacklistActionStatus.AwaitingManualConfirm,
                    $"已開啟 {displayTarget} 的遊戲黑名單確認視窗（半自動模式），請手動點擊「是」完成加入。"));
            }
            else
            {
                this.cooldownUntilByKey[req.TrackKey] = now + cooldown;
                this.failureCountByKey.Remove(req.TrackKey);
                this.lastKnownStatusByKey[req.TrackKey] = EvictionStatus.AwaitingManualConfirm;
                this.ResetToIdle(now, PostAttemptPause);
                this.EvictionFinished?.Invoke(new EvictionResultInfo(
                    req.PlayerName,
                    req.HomeWorld,
                    req.IsManual,
                    EvictionStatus.AwaitingManualConfirm,
                    $"已開啟 {req.PlayerName} 的驅離確認視窗（半自動模式），請手動點擊「是」完成驅離。"));
            }

            return;
        }

        // 若確認按鈕尚未就緒，先等待下幀直到啟用或步驟逾時，避免單幀初始化延遲誤判
        if (yesNo->YesButton != null && !yesNo->YesButton->IsEnabled)
            return;

        try
        {
            yesNo->AtkUnitBase.FireCallbackInt(0);

            if (isBlacklistAction)
            {
                this.blacklistCooldownUntilByKey[req.TrackKey] = now + cooldown;
                this.blacklistFailureCountByKey.Remove(req.TrackKey);
                this.lastKnownBlacklistStatusByKey[req.TrackKey] = GameBlacklistActionStatus.Succeeded;
                this.ResetToIdle(now, PostBlacklistPause);
                this.GameBlacklistFinished?.Invoke(new GameBlacklistActionResultInfo(
                    req.PlayerName,
                    req.HomeWorld,
                    req.IsManual,
                    GameBlacklistActionStatus.Succeeded,
                    $"已將玩家加入遊戲黑名單：{displayTarget}"));
            }
            else
            {
                this.cooldownUntilByKey[req.TrackKey] = now + cooldown;
                this.failureCountByKey.Remove(req.TrackKey);
                this.lastKnownStatusByKey[req.TrackKey] = EvictionStatus.Succeeded;
                this.ResetToIdle(now, PostAttemptPause);
                this.EvictionFinished?.Invoke(new EvictionResultInfo(
                    req.PlayerName,
                    req.HomeWorld,
                    req.IsManual,
                    EvictionStatus.Succeeded,
                    $"已自動驅離玩家：{displayTarget}"));
            }
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "送出 SelectYesno 確認回呼失敗");
            var label = isBlacklistAction ? "加入遊戲黑名單" : "驅離";
            this.CompleteActiveWithFailure(now, permanentSkip: false, $"確認{label} {req.PlayerName} 失敗：{ex.Message}");
        }
    }

    private void CompleteActiveWithFailure(DateTimeOffset now, bool permanentSkip, string reason)
    {
        var req = this.activeRequest;
        this.CloseContextMenuIfOpenedByUs();
        this.ResetToIdle(now, PostAttemptPause);

        if (req != null)
        {
            this.CompleteRequestFailureDirect(req, now, permanentSkip, reason);
        }
    }

    private void CompleteRequestFailureDirect(ContextActionRequest req, DateTimeOffset now, bool permanentSkip, string reason)
    {
        var cooldown = TimeSpan.FromSeconds(Math.Clamp(this.config.AutoEvictCooldownSeconds, 3f, 300f));
        var maxRetries = Math.Clamp(this.config.AutoEvictMaxRetriesPerVisit, 1, 10);

        if (req.ActionKind == ContextActionKind.AddToGameBlacklist)
        {
            this.blacklistCooldownUntilByKey[req.TrackKey] = now + cooldown;
            var failures = this.blacklistFailureCountByKey.TryGetValue(req.TrackKey, out var prev) ? prev + 1 : 1;
            this.blacklistFailureCountByKey[req.TrackKey] = failures;

            GameBlacklistActionStatus finalStatus;
            if (permanentSkip || failures >= maxRetries)
            {
                this.blacklistSkippedUnavailableKeys.Add(req.TrackKey);
                finalStatus = GameBlacklistActionStatus.SkippedUnavailable;
            }
            else
            {
                finalStatus = GameBlacklistActionStatus.CoolingDown;
            }

            this.lastKnownBlacklistStatusByKey[req.TrackKey] = finalStatus;
            this.GameBlacklistFinished?.Invoke(new GameBlacklistActionResultInfo(
                req.PlayerName,
                req.HomeWorld,
                req.IsManual,
                finalStatus,
                reason));
            return;
        }

        this.cooldownUntilByKey[req.TrackKey] = now + cooldown;
        var evictFailures = this.failureCountByKey.TryGetValue(req.TrackKey, out var prevEvict) ? prevEvict + 1 : 1;
        this.failureCountByKey[req.TrackKey] = evictFailures;

        EvictionStatus evictFinalStatus;
        if (permanentSkip || evictFailures >= maxRetries)
        {
            this.skippedNoPermissionKeys.Add(req.TrackKey);
            evictFinalStatus = EvictionStatus.SkippedNoPermission;
        }
        else
        {
            evictFinalStatus = EvictionStatus.CoolingDown;
        }

        this.lastKnownStatusByKey[req.TrackKey] = evictFinalStatus;
        this.EvictionFinished?.Invoke(new EvictionResultInfo(
            req.PlayerName,
            req.HomeWorld,
            req.IsManual,
            evictFinalStatus,
            reason));
    }

    private bool IsAlreadyInGameBlacklist(BlockMatchInfo blockMatch, ulong accountId, ulong contentId)
    {
        return blockMatch.IsGameBlacklisted
               || this.gameBlacklistService.CheckPlayer(accountId, contentId) != BlockMatchSource.None;
    }

    private void AbortActiveIfAny(bool closeMenu)
    {
        if (closeMenu)
        {
            this.CloseContextMenuIfOpenedByUs();
        }

        this.ResetToIdle(DateTimeOffset.UtcNow, PostAttemptPause);
    }

    private void ResetToIdle(DateTimeOffset now, TimeSpan pause)
    {
        this.activeRequest = null;
        this.currentStep = EvictionStep.Idle;
        this.openedContextMenuByUs = false;
        this.nextDispatchAfterUtc = now + pause;
    }

    private unsafe void CloseContextMenuIfOpenedByUs()
    {
        if (!this.openedContextMenuByUs)
            return;

        this.openedContextMenuByUs = false;
        try
        {
            var agentContext = AgentContext.Instance();
            var addon = agentContext != null ? this.GetActiveContextMenuAddon(agentContext) : null;
            if (addon != null && addon->AtkUnitBase.IsVisible)
            {
                addon->AtkUnitBase.Close(false);
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "關閉 ContextMenu 時發生例外");
        }
    }

    private unsafe bool IsAnyBlockingGameUiOpen()
    {
        try
        {
            var agentContext = AgentContext.Instance();
            if (agentContext != null && agentContext->IsAddonShown())
                return true;

            var contextAddon = this.gameGui.GetAddonByName<AddonContextMenu>("ContextMenu");
            if (contextAddon != null && contextAddon->AtkUnitBase.IsVisible)
                return true;

            var yesNoAddon = this.gameGui.GetAddonByName<AddonSelectYesno>("SelectYesno");
            if (yesNoAddon != null && yesNoAddon->AtkUnitBase.IsVisible)
                return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "檢查遊戲 UI 狀態失敗");
        }

        return false;
    }

    private unsafe AddonContextMenu* GetActiveContextMenuAddon(AgentContext* agentContext)
    {
        if (agentContext != null && agentContext->AddonId != 0)
        {
            var unitMgr = RaptureAtkUnitManager.Instance();
            if (unitMgr != null)
            {
                var unit = unitMgr->GetAddonById((ushort)agentContext->AddonId);
                if (unit != null)
                    return (AddonContextMenu*)unit;
            }
        }

        var subAddon = this.gameGui.GetAddonByName<AddonContextMenu>("ContextSub");
        if (subAddon != null && subAddon->AtkUnitBase.IsVisible)
            return subAddon;

        return this.gameGui.GetAddonByName<AddonContextMenu>("ContextMenu");
    }

    private unsafe void CaptureOpenContextMenuForDiagnostics()
    {
        try
        {
            var agentContext = AgentContext.Instance();
            if (agentContext == null || !agentContext->IsAddonShown())
            {
                this.lastCapturedMenuIndex = byte.MaxValue;
                return;
            }

            var menuIdx = agentContext->ContextMenuIndex;
            if (menuIdx == this.lastCapturedMenuIndex)
                return;

            var entries = this.ReadMenuEntries(agentContext->CurrentContextMenu);
            if (entries.Count == 0)
                return;

            this.lastCapturedMenuIndex = menuIdx;
            if (menuIdx == 0)
                this.lastMainMenuSnapshot = entries;
            else
                this.lastSubMenuSnapshot = entries;

            this.lastMenuCapturedAtUtc = DateTimeOffset.UtcNow;
        }
        catch
        {
            // 被動診斷擷取失敗不影響主流程
        }
    }

    private unsafe IReadOnlyList<ContextMenuEntrySnapshot> ReadMenuEntries(ContextMenu* menu)
    {
        if (menu == null)
            return [];

        var count = Math.Clamp((int)menu->CurrentEventIndex, 0, 32);
        if (count == 0)
            return [];

        var eventParams = menu->EventParams;
        var eventIds = menu->EventIds;
        var disabledMask = menu->ContextItemDisabledMask;
        var subMenuMask = menu->ContextSubMenuMask;

        // 動態判斷 EventParams 的文字起始索引（FFXIV 通常 [0] 為數量 Int、[1 + i] 為項目字串；若 [0] 即為字串則為 0-based）
        var baseOffset = 0;
        if (eventParams.Length > 1 && !IsStringAtkValue(eventParams[0]) && IsStringAtkValue(eventParams[1]))
        {
            baseOffset = 1;
        }

        var list = new List<ContextMenuEntrySnapshot>(count);
        for (var i = 0; i < count; i++)
        {
            var paramIdx = baseOffset + i;
            if (paramIdx >= eventParams.Length)
                break;

            var label = ReadAtkValueString(eventParams[paramIdx]);
            var eventId = i < eventIds.Length ? eventIds[i] : (byte)0;
            var isDisabled = (disabledMask & (1u << i)) != 0;
            var isSubMenu = (subMenuMask & (1u << i)) != 0;

            list.Add(new ContextMenuEntrySnapshot(i, label, eventId, isDisabled, isSubMenu));
        }

        return list;
    }

    private static bool IsStringAtkValue(AtkValue value)
    {
        var baseType = (ValueType)((int)value.Type & (int)ValueType.TypeMask);
        return baseType is ValueType.String or ValueType.String8;
    }

    private static string ReadAtkValueString(AtkValue value)
    {
        if (!IsStringAtkValue(value))
            return string.Empty;

        return value.String.HasValue ? value.String.ToString() : string.Empty;
    }

    private IPlayerCharacter? FindPlayerByEntityId(uint entityId)
    {
        if (!PlayerObjectFilter.IsValidNetworkedEntityId(entityId))
            return null;

        foreach (var obj in this.objectTable.PlayerObjects)
        {
            if (obj is IPlayerCharacter pc
                && PlayerObjectFilter.IsNetworkedCharacterSlot(pc.ObjectIndex)
                && pc.EntityId == entityId)
                return pc;
        }

        return null;
    }
}
