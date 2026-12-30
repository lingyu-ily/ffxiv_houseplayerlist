using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HousePlayerList.Core;
using HousePlayerList.Models;
using HousePlayerList.Overlay;
using HousePlayerList.Services;
using HousePlayerList.Windows;

namespace HousePlayerList;

public sealed class Plugin : IDalamudPlugin
{
    private const string ShortCommand = "/hpl";
    private const string LongCommand = "/houseplayerlist";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IFramework framework;
    private readonly IChatGui chatGui;
    private readonly WindowSystem windowSystem = new("HousePlayerList");

    private readonly Configuration configuration;
    private readonly GameBlacklistService gameBlacklistService;
    private readonly PreBlockListService preBlockService;
    private readonly HousingEvictionService evictionService;
    private readonly HousingTrackerService tracker;
    private readonly SoundNotificationService soundService;
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;
    private readonly PlayerMarkerOverlay markerOverlay;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IClientState clientState,
        IObjectTable objectTable,
        IGameGui gameGui,
        ITargetManager targetManager,
        IDataManager dataManager,
        IFramework framework,
        IChatGui chatGui,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.framework = framework;
        this.chatGui = chatGui;

        this.configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.configuration.Initialize(pluginInterface);

        this.gameBlacklistService = new GameBlacklistService(log);
        this.preBlockService = new PreBlockListService(this.configuration, this.gameBlacklistService);
        this.evictionService = new HousingEvictionService(gameGui, objectTable, log, this.configuration, this.gameBlacklistService);

        this.tracker = new HousingTrackerService(
            clientState,
            objectTable,
            targetManager,
            dataManager,
            log,
            this.configuration,
            this.preBlockService,
            this.evictionService);

        this.soundService = new SoundNotificationService(log);
        var radarRenderer = new RadarRenderer(this.configuration, this.tracker);
        this.configWindow = new ConfigWindow(
            this.configuration,
            this.tracker,
            this.soundService,
            this.preBlockService,
            this.evictionService);
        this.mainWindow = new MainWindow(
            this.configuration,
            this.tracker,
            radarRenderer,
            this.preBlockService,
            this.evictionService,
            this.OpenConfigUi);
        this.markerOverlay = new PlayerMarkerOverlay(gameGui, this.configuration, this.tracker);

        this.windowSystem.AddWindow(this.mainWindow);
        this.windowSystem.AddWindow(this.configWindow);

        this.tracker.HousingStateChanged += this.OnHousingStateChanged;
        this.tracker.PlayersEntered += this.OnPlayersEntered;
        this.tracker.BlockedPlayersDetected += this.OnBlockedPlayersDetected;
        this.evictionService.EvictionFinished += this.OnEvictionFinished;
        this.evictionService.GameBlacklistFinished += this.OnGameBlacklistFinished;

        this.commandManager.AddHandler(ShortCommand, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "開啟/關閉房屋玩家列表（子指令：config / compact / bg / lock / sound / markall / clear / block）",
        });
        this.commandManager.AddHandler(LongCommand, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "開啟/關閉房屋玩家列表（與 /hpl 相同）",
        });

        this.framework.Update += this.OnFrameworkUpdate;
        this.pluginInterface.UiBuilder.Draw += this.OnDrawUi;
        this.pluginInterface.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        this.pluginInterface.UiBuilder.OpenMainUi += this.OpenMainUi;
    }

    public void Dispose()
    {
        this.framework.Update -= this.OnFrameworkUpdate;
        this.pluginInterface.UiBuilder.Draw -= this.OnDrawUi;
        this.pluginInterface.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        this.pluginInterface.UiBuilder.OpenMainUi -= this.OpenMainUi;
        this.tracker.HousingStateChanged -= this.OnHousingStateChanged;
        this.tracker.PlayersEntered -= this.OnPlayersEntered;
        this.tracker.BlockedPlayersDetected -= this.OnBlockedPlayersDetected;
        this.evictionService.EvictionFinished -= this.OnEvictionFinished;
        this.evictionService.GameBlacklistFinished -= this.OnGameBlacklistFinished;

        this.commandManager.RemoveHandler(ShortCommand);
        this.commandManager.RemoveHandler(LongCommand);

        this.windowSystem.RemoveAllWindows();
    }

    private void OnFrameworkUpdate(IFramework _)
    {
        this.tracker.Update();
    }

    private void OnDrawUi()
    {
        this.markerOverlay.Draw();
        this.windowSystem.Draw();
    }

    private void OnHousingStateChanged(bool inHousing)
    {
        if (inHousing && this.configuration.AutoOpenInHouse)
        {
            this.mainWindow.IsOpen = true;
        }
        else if (!inHousing && this.configuration.AutoCloseOutsideHouse)
        {
            this.mainWindow.IsOpen = false;
        }
    }

    private void OnPlayersEntered(IReadOnlyList<HousePlayerInfo> enteredPlayers, bool shouldPlaySound)
    {
        var names = PlayerObjectFilter.FormatEnteredPlayerNames(enteredPlayers);
        if (string.IsNullOrEmpty(names))
            return;

        if (shouldPlaySound && this.configuration.EnableEnterSound)
        {
            this.soundService.PlayChatSound(this.configuration.EnterSoundId);
        }

        if (this.configuration.PrintEnterChatMessage)
        {
            this.chatGui.Print($"[HousePlayerList] 玩家進入房屋：{names}");
        }
    }

    private void OnBlockedPlayersDetected(IReadOnlyList<HousePlayerInfo> blockedPlayers)
    {
        if (blockedPlayers.Count == 0)
            return;

        if (this.configuration.EnableBlockedAlertSound)
        {
            this.soundService.PlayChatSound(this.configuration.BlockedAlertSoundId);
        }

        if (this.configuration.PrintEvictionChatMessages)
        {
            var summary = string.Join("、", blockedPlayers.Select(p =>
            {
                var notePart = string.IsNullOrEmpty(p.BlockMatch.Note) ? string.Empty : $"：{p.BlockMatch.Note}";
                return $"{p.Name}（{p.BlockMatch.SourceSummary}{notePart}）";
            }));
            this.chatGui.Print($"[HousePlayerList] 偵測到封鎖名單玩家：{summary}");
        }
    }

    private void OnEvictionFinished(EvictionResultInfo result)
    {
        if ((result.IsManual || this.configuration.PrintEvictionChatMessages) && !string.IsNullOrEmpty(result.Message))
        {
            this.chatGui.Print($"[HousePlayerList] {result.Message}");
        }
    }

    private void OnGameBlacklistFinished(GameBlacklistActionResultInfo result)
    {
        if ((result.IsManual || this.configuration.PrintEvictionChatMessages) && !string.IsNullOrEmpty(result.Message))
        {
            this.chatGui.Print($"[HousePlayerList] {result.Message}");
        }
    }

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            this.mainWindow.Toggle();
            return;
        }

        var firstSpace = trimmed.IndexOf(' ');
        var sub = (firstSpace < 0 ? trimmed : trimmed[..firstSpace]).ToLowerInvariant();
        var rest = firstSpace < 0 ? string.Empty : trimmed[(firstSpace + 1)..].Trim();

        switch (sub)
        {
            case "config":
            case "cfg":
            case "設定":
                this.OpenConfigUi();
                break;

            case "compact":
            case "mini":
            case "簡化":
                this.configuration.CompactMode = !this.configuration.CompactMode;
                this.configuration.Save();
                this.chatGui.Print($"[HousePlayerList] 已切換為{(this.configuration.CompactMode ? "簡化模式" : "完整模式")}。");
                break;

            case "bg":
            case "nobg":
            case "transparent":
            case "無背景":
                this.configuration.CompactNoBackground = !this.configuration.CompactNoBackground;
                if (this.configuration.CompactNoBackground && !this.configuration.CompactMode)
                {
                    this.configuration.CompactMode = true;
                }

                this.configuration.Save();
                this.chatGui.Print($"[HousePlayerList] 簡化模式無背景已{(this.configuration.CompactNoBackground ? "開啟" : "關閉")}。");
                break;

            case "lock":
            case "鎖定":
                this.configuration.CompactLockWindow = !this.configuration.CompactLockWindow;
                this.configuration.Save();
                this.chatGui.Print($"[HousePlayerList] 簡化模式視窗已{(this.configuration.CompactLockWindow ? "鎖定" : "解除鎖定")}。");
                break;

            case "sound":
            case "sfx":
            case "提示音":
                this.configuration.EnableEnterSound = !this.configuration.EnableEnterSound;
                this.configuration.Save();
                this.chatGui.Print($"[HousePlayerList] 進屋提示音已{(this.configuration.EnableEnterSound ? $"開啟（SE {this.configuration.EnterSoundId}）" : "關閉")}。");
                break;

            case "markall":
            case "all":
                this.tracker.MarkAll();
                this.chatGui.Print($"[HousePlayerList] 已標記目前屋內所有玩家（共 {this.tracker.MarkedCount} 人）。");
                break;

            case "clear":
            case "unmark":
                this.tracker.ClearMarks();
                this.chatGui.Print("[HousePlayerList] 已清除所有玩家位置標記。");
                break;

            case "block":
            case "ban":
            case "封鎖":
                this.HandleBlockCommand(rest);
                break;

            default:
                this.mainWindow.Toggle();
                break;
        }
    }

    private void HandleBlockCommand(string args)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            this.PrintBlockListSummary();
            return;
        }

        var firstSpace = args.IndexOf(' ');
        var action = (firstSpace < 0 ? args : args[..firstSpace]).ToLowerInvariant();
        var payload = firstSpace < 0 ? string.Empty : args[(firstSpace + 1)..].Trim();

        switch (action)
        {
            case "list":
            case "ls":
            case "列表":
                this.PrintBlockListSummary();
                break;

            case "add":
            case "新增":
                var (target, note) = PreBlockMatcher.ParseAddCommandArgs(payload);
                if (!target.IsValid)
                {
                    this.chatGui.Print("[HousePlayerList] 用法：/hpl block add <角色名[@伺服器]> [| 備註]");
                    return;
                }

                var (added, updated, entry) = this.preBlockService.AddOrUpdate(target.Name, target.HomeWorld, note);
                if (entry == null)
                {
                    this.chatGui.Print("[HousePlayerList] 新增失敗，請確認角色名稱格式。");
                    return;
                }

                var noteSuffix = string.IsNullOrEmpty(entry.Note) ? string.Empty : $"（備註：{entry.Note}）";
                if (added)
                    this.chatGui.Print($"[HousePlayerList] 已加入預先封鎖名單：{entry.DisplayTarget}{noteSuffix}");
                else if (updated)
                    this.chatGui.Print($"[HousePlayerList] 已更新預先封鎖名單：{entry.DisplayTarget}{noteSuffix}");
                else
                    this.chatGui.Print($"[HousePlayerList] {entry.DisplayTarget} 已在預先封鎖名單中。");
                break;

            case "remove":
            case "rm":
            case "del":
            case "delete":
            case "移除":
                if (string.IsNullOrWhiteSpace(payload))
                {
                    this.chatGui.Print("[HousePlayerList] 用法：/hpl block remove <角色名[@伺服器] 或 編號>");
                    return;
                }

                if (this.preBlockService.RemoveByQuery(payload, out var removedTarget))
                    this.chatGui.Print($"[HousePlayerList] 已自預先封鎖名單移除：{removedTarget}");
                else
                    this.chatGui.Print($"[HousePlayerList] 找不到符合「{payload}」的預先封鎖項目。");
                break;

            case "clear":
            case "清空":
                if (!string.Equals(payload, "confirm", StringComparison.OrdinalIgnoreCase))
                {
                    this.chatGui.Print($"[HousePlayerList] 目前共有 {this.preBlockService.Entries.Count} 筆自訂預先封鎖名單，確認清空請輸入：/hpl block clear confirm");
                    return;
                }

                var cleared = this.preBlockService.ClearAll();
                this.chatGui.Print($"[HousePlayerList] 已清空自訂預先封鎖名單（共 {cleared} 筆）。");
                break;

            case "auto":
            case "自動":
                this.configuration.EnableAutoEviction = ParseToggleArg(payload, this.configuration.EnableAutoEviction);
                this.configuration.Save();
                var afkSuffix = this.configuration.AutoEvictOnlyWhenAfk ? "（僅離開狀態）" : string.Empty;
                this.chatGui.Print($"[HousePlayerList] 入屋自動驅離已{(this.configuration.EnableAutoEviction ? "開啟" : "關閉")}{afkSuffix}。");
                break;

            case "afk":
            case "離開":
                this.configuration.AutoEvictOnlyWhenAfk = ParseToggleArg(payload, this.configuration.AutoEvictOnlyWhenAfk);
                this.configuration.Save();
                this.chatGui.Print($"[HousePlayerList] 僅在離開（AFK）狀態執行自動驅離已{(this.configuration.AutoEvictOnlyWhenAfk ? "開啟" : "關閉")}。");
                break;

            case "kick":
            case "evict":
            case "驅離":
                if (string.IsNullOrWhiteSpace(payload))
                {
                    this.chatGui.Print("[HousePlayerList] 用法：/hpl block kick <屋內玩家名稱>");
                    return;
                }

                if (this.tracker.CurrentZoneKind is not (HousingZoneKind.Indoor or HousingZoneKind.Outdoor))
                {
                    this.chatGui.Print("[HousePlayerList] 目前不在房屋室內或庭院區域，無法執行驅離。");
                    return;
                }

                var player = this.tracker.FindPlayerByName(payload);
                if (player == null)
                {
                    this.chatGui.Print($"[HousePlayerList] 在目前房屋內找不到名稱包含「{payload}」的玩家。");
                    return;
                }

                if (this.evictionService.EnqueueManualEviction(player))
                    this.chatGui.Print($"[HousePlayerList] 已排入驅離：{player.Name}");
                else
                    this.chatGui.Print($"[HousePlayerList] {player.Name} 已在驅離佇列中或無法排入。");
                break;

            case "autoblist":
            case "autoblacklist":
            case "自動黑名單":
                this.configuration.AutoAddPreBlockedToGameBlacklist = ParseToggleArg(payload, this.configuration.AutoAddPreBlockedToGameBlacklist);
                this.configuration.Save();
                var blistAfkSuffix = this.configuration.AutoEvictOnlyWhenAfk ? "（僅離開狀態）" : string.Empty;
                this.chatGui.Print($"[HousePlayerList] 預先封鎖名單進屋自動加入遊戲黑名單已{(this.configuration.AutoAddPreBlockedToGameBlacklist ? "開啟" : "關閉")}{blistAfkSuffix}。");
                break;

            case "blist":
            case "blacklist":
            case "黑名單":
            case "加黑名單":
                if (string.IsNullOrWhiteSpace(payload))
                {
                    this.chatGui.Print("[HousePlayerList] 用法：/hpl block blist <屋內玩家名稱>");
                    return;
                }

                if (!this.tracker.IsInActiveZone)
                {
                    this.chatGui.Print("[HousePlayerList] 目前不在房屋或活動偵測區域，無法透過物件表加入遊戲黑名單。");
                    return;
                }

                var blistPlayer = this.tracker.FindPlayerByName(payload);
                if (blistPlayer == null)
                {
                    this.chatGui.Print($"[HousePlayerList] 在目前區域找不到名稱包含「{payload}」的玩家。");
                    return;
                }

                if (blistPlayer.BlockMatch.IsGameBlacklisted
                    || blistPlayer.BlacklistActionStatus == GameBlacklistActionStatus.AlreadyBlacklisted
                    || this.gameBlacklistService.CheckPlayer(blistPlayer.AccountId, blistPlayer.ContentId) != BlockMatchSource.None)
                {
                    this.chatGui.Print($"[HousePlayerList] {blistPlayer.Name} 已在遊戲內建黑名單中。");
                    return;
                }

                if (this.evictionService.EnqueueManualBlacklist(blistPlayer))
                    this.chatGui.Print($"[HousePlayerList] 已排入加入遊戲黑名單：{blistPlayer.Name}");
                else
                    this.chatGui.Print($"[HousePlayerList] {blistPlayer.Name} 已在加入遊戲黑名單佇列中或無法排入。");
                break;

            case "dump":
            case "診斷":
                this.PrintContextMenuDiagnostics();
                break;

            default:
                this.chatGui.Print("[HousePlayerList] /hpl block 子指令：list / add <名稱[@伺服器]> [| 備註] / remove <名稱或編號> / clear confirm / auto [on|off] / autoblist [on|off] / afk [on|off] / blist <名稱> / kick <名稱> / dump");
                break;
        }
    }

    private void PrintBlockListSummary()
    {
        var entries = this.preBlockService.Entries;
        var gameSnap = this.preBlockService.GetGameBlacklistSnapshot();
        var autoText = this.configuration.EnableAutoEviction ? "開啟" : "關閉";
        var autoBlistText = this.configuration.AutoAddPreBlockedToGameBlacklist ? "開啟" : "關閉";
        var afkText = this.configuration.AutoEvictOnlyWhenAfk ? "僅離開(AFK)" : "不限狀態";
        var countText = gameSnap.MaxCount > 0 ? $"{gameSnap.Count}/{gameSnap.MaxCount} 筆" : $"{gameSnap.Count} 筆";
        var gameText = this.configuration.MergeGameBlacklist
            ? (gameSnap.IsAvailable ? $"合併開啟（{countText}）" : "合併開啟（待載入）")
            : "已關閉";

        this.chatGui.Print($"[HousePlayerList] 預先封鎖名單：{entries.Count} 筆（啟用 {this.preBlockService.EnabledCount} 筆）｜遊戲黑名單：{gameText}｜自動驅離：{autoText}｜自動加黑名單：{autoBlistText}（{afkText}）");

        var maxPreview = Math.Min(entries.Count, 12);
        for (var i = 0; i < maxPreview; i++)
        {
            var e = entries[i];
            var status = e.Enabled ? string.Empty : "[停用] ";
            var note = string.IsNullOrEmpty(e.Note) ? string.Empty : $" | {e.Note}";
            this.chatGui.Print($"  {i + 1}. {status}{e.DisplayTarget}{note}");
        }

        if (entries.Count > maxPreview)
        {
            this.chatGui.Print($"  ...其餘 {entries.Count - maxPreview} 筆請於設定視窗檢視。");
        }
    }

    private void PrintContextMenuDiagnostics()
    {
        var main = this.evictionService.LastMainMenuSnapshot;
        var sub = this.evictionService.LastSubMenuSnapshot;

        if (main.Count == 0 && sub.Count == 0)
        {
            this.chatGui.Print("[HousePlayerList] 尚未擷取到任何右鍵選單紀錄；請先在屋內對任一玩家點右鍵開啟選單後再執行 /hpl block dump。");
            return;
        }

        if (main.Count > 0)
        {
            this.chatGui.Print($"[HousePlayerList] 最近主右鍵選單（{main.Count} 項）：");
            foreach (var item in main)
            {
                this.chatGui.Print($"  [{item.Index}] {item.Label} (Sub={item.IsSubMenu}, Disabled={item.IsDisabled}, EventId={item.EventId})");
            }
        }

        if (sub.Count > 0)
        {
            this.chatGui.Print($"[HousePlayerList] 最近子選單（{sub.Count} 項）：");
            foreach (var item in sub)
            {
                this.chatGui.Print($"  [{item.Index}] {item.Label} (Sub={item.IsSubMenu}, Disabled={item.IsDisabled}, EventId={item.EventId})");
            }
        }
    }

    private static bool ParseToggleArg(string payload, bool currentValue) => payload.ToLowerInvariant() switch
    {
        "on" or "1" or "true" or "開" or "開啟" => true,
        "off" or "0" or "false" or "關" or "關閉" => false,
        _ => !currentValue,
    };

    private void OpenMainUi()
    {
        this.mainWindow.IsOpen = true;
    }

    private void OpenConfigUi()
    {
        this.configWindow.IsOpen = true;
    }
}
