using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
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

        this.tracker = new HousingTrackerService(
            clientState,
            objectTable,
            targetManager,
            dataManager,
            log,
            this.configuration);

        this.soundService = new SoundNotificationService(log);
        var radarRenderer = new RadarRenderer(this.configuration, this.tracker);
        this.configWindow = new ConfigWindow(this.configuration, this.tracker, this.soundService);
        this.mainWindow = new MainWindow(this.configuration, this.tracker, radarRenderer, this.OpenConfigUi);
        this.markerOverlay = new PlayerMarkerOverlay(gameGui, this.configuration, this.tracker);

        this.windowSystem.AddWindow(this.mainWindow);
        this.windowSystem.AddWindow(this.configWindow);

        this.tracker.HousingStateChanged += this.OnHousingStateChanged;
        this.tracker.PlayersEntered += this.OnPlayersEntered;

        this.commandManager.AddHandler(ShortCommand, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "開啟/關閉房屋玩家列表（子指令：config / compact / bg / lock / sound / markall / clear）",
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
        if (shouldPlaySound && this.configuration.EnableEnterSound)
        {
            this.soundService.PlayChatSound(this.configuration.EnterSoundId);
        }

        if (this.configuration.PrintEnterChatMessage && enteredPlayers.Count > 0)
        {
            var names = string.Join("、", enteredPlayers.Select(p => p.Name));
            this.chatGui.Print($"[HousePlayerList] 玩家進入房屋：{names}");
        }
    }

    private void OnCommand(string command, string args)
    {
        var sub = args.Trim().ToLowerInvariant();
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

            default:
                this.mainWindow.Toggle();
                break;
        }
    }

    private void OpenMainUi()
    {
        this.mainWindow.IsOpen = true;
    }

    private void OpenConfigUi()
    {
        this.configWindow.IsOpen = true;
    }
}
