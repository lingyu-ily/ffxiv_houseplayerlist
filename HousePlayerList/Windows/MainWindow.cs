using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HousePlayerList.Core;
using HousePlayerList.Models;
using HousePlayerList.Services;

namespace HousePlayerList.Windows;

/// <summary>房屋內玩家列表主視窗。</summary>
public sealed class MainWindow : Window
{
    private static readonly string[] SortModeLabels =
    [
        "距離由近到遠",
        "名稱 (A-Z)",
        "高度（樓上優先）",
        "職業",
    ];

    private readonly Configuration config;
    private readonly HousingTrackerService tracker;
    private readonly RadarRenderer radarRenderer;
    private readonly PreBlockListService preBlockService;
    private readonly HousingEvictionService evictionService;
    private readonly Action openConfigAction;

    private string searchQuery = string.Empty;
    private bool pushedCompactNoBgStyles;

    // 快速加入預先封鎖彈窗狀態
    private bool openQuickBlockPopup;
    private uint quickBlockEntityId;
    private string quickBlockName = string.Empty;
    private string quickBlockWorld = string.Empty;
    private bool quickBlockRestrictWorld = true;
    private bool quickBlockAlreadyInGameBlacklist;
    private string quickBlockNote = string.Empty;

    public MainWindow(
        Configuration config,
        HousingTrackerService tracker,
        RadarRenderer radarRenderer,
        PreBlockListService preBlockService,
        HousingEvictionService evictionService,
        Action openConfigAction)
        : base("房屋玩家列表###HousePlayerListMain")
    {
        this.config = config;
        this.tracker = tracker;
        this.radarRenderer = radarRenderer;
        this.preBlockService = preBlockService;
        this.evictionService = evictionService;
        this.openConfigAction = openConfigAction;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(390, 280),
            MaximumSize = new Vector2(960, 1200),
        };
        this.Size = new Vector2(465, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw()
    {
        this.pushedCompactNoBgStyles = false;

        if (this.config.CompactMode)
        {
            this.SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(150, 64),
                MaximumSize = new Vector2(600, 900),
            };

            var flags = ImGuiWindowFlags.NoCollapse;
            if (this.config.CompactLockWindow)
            {
                flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
            }

            if (this.config.CompactNoBackground)
            {
                flags |= ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoTitleBar;
                this.BgAlpha = 0f;
                ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6f, 4f));
                this.pushedCompactNoBgStyles = true;
            }
            else
            {
                this.BgAlpha = null;
            }

            this.Flags = flags;
        }
        else
        {
            this.SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(390, 280),
                MaximumSize = new Vector2(960, 1200),
            };
            this.Flags = ImGuiWindowFlags.None;
            this.BgAlpha = null;
        }

        base.PreDraw();
    }

    public override void PostDraw()
    {
        base.PostDraw();

        if (this.pushedCompactNoBgStyles)
        {
            ImGui.PopStyleVar(2);
            this.pushedCompactNoBgStyles = false;
        }
    }

    public override void Draw()
    {
        if (this.config.CompactMode)
        {
            this.DrawCompactView();
            return;
        }

        this.DrawHeaderBar();
        ImGui.Separator();

        if (!this.tracker.IsInActiveZone)
        {
            ImGui.Spacing();
            ImGui.TextWrapped("目前不在房屋室內區域。進入個人房、部隊房、公寓或地下工房後將自動列出屋內玩家。");
            ImGui.Spacing();
            if (ImGui.Button("開啟設定"))
            {
                this.openConfigAction();
            }

            return;
        }

        this.DrawToolbar();

        if (this.config.ShowBlockedPlayersPanel)
        {
            this.DrawBlockedAlertPanel();
        }

        if (this.config.ShowRadar)
        {
            if (ImGui.CollapsingHeader("2D 房屋平面雷達", ImGuiTreeNodeFlags.DefaultOpen))
            {
                this.radarRenderer.Draw();
                ImGui.Spacing();
            }
        }

        this.DrawPlayerTable();
        this.DrawQuickBlockPopup();
    }

    private void DrawHeaderBar()
    {
        var zoneColor = this.tracker.IsInActiveZone
            ? new Vector4(0.30f, 0.92f, 0.55f, 1.0f)
            : new Vector4(0.75f, 0.75f, 0.75f, 1.0f);

        ImGui.TextColored(zoneColor, $"● {this.tracker.CurrentZoneDisplayName}");
        ImGui.SameLine();
        ImGui.TextDisabled($"| 人數：{this.tracker.Players.Count}  標記：{(this.config.MarkAllByDefault ? "全部" : this.tracker.MarkedCount.ToString())}");

        var blockedCount = this.tracker.BlockedPlayerCount;
        if (blockedCount > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(this.config.BlockedHighlightColor, $"| 封鎖：{blockedCount}");
        }

        var style = ImGui.GetStyle();
        var compactWidth = ImGui.CalcTextSize("簡化").X + (style.FramePadding.X * 2f);
        var configWidth = ImGui.CalcTextSize("設定").X + (style.FramePadding.X * 2f);
        var totalButtonsWidth = compactWidth + configWidth + style.ItemSpacing.X;
        var rightAlign = ImGui.GetWindowContentRegionMax().X - totalButtonsWidth;
        if (rightAlign > ImGui.GetCursorPosX())
        {
            ImGui.SameLine(rightAlign);
        }
        else
        {
            ImGui.SameLine();
        }

        if (ImGui.SmallButton("簡化"))
        {
            this.config.CompactMode = true;
            this.config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("切換為只顯示玩家列表的簡化模式（右鍵可切換無背景或切回完整模式）");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("設定"))
        {
            this.openConfigAction();
        }
    }

    private void DrawBlockedAlertPanel()
    {
        var blockedPlayers = this.tracker.Players.Where(p => p.IsBlocked && !p.IsLocalPlayer).ToList();
        if (blockedPlayers.Count == 0)
            return;

        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.55f, 0.12f, 0.12f, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.68f, 0.16f, 0.16f, 0.92f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.75f, 0.20f, 0.20f, 1.0f));
        var open = ImGui.CollapsingHeader($"封鎖名單警示（屋內命中 {blockedPlayers.Count} 人）###BlockedAlertPanel", ImGuiTreeNodeFlags.DefaultOpen);
        ImGui.PopStyleColor(3);

        if (!open)
            return;

        foreach (var player in blockedPlayers)
        {
            ImGui.PushID($"BlockedPanel_{player.EntityId}");

            var targetLabel = string.IsNullOrEmpty(player.HomeWorld)
                ? player.Name
                : $"{player.Name}@{player.HomeWorld}";

            ImGui.TextColored(this.config.BlockedHighlightColor, $"● {targetLabel}");
            ImGui.SameLine();
            ImGui.TextDisabled($"[{player.BlockMatch.SourceSummary}]");

            var statusText = FormatEvictionStatus(player.EvictionStatus);
            if (!string.IsNullOrEmpty(statusText))
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"({statusText})");
            }

            var blacklistStatusText = FormatBlacklistActionStatus(player.BlacklistActionStatus);
            if (!string.IsNullOrEmpty(blacklistStatusText))
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"({blacklistStatusText})");
            }

            if (!string.IsNullOrEmpty(player.BlockMatch.Note))
            {
                ImGui.Indent(12f);
                ImGui.TextDisabled($"備註：{player.BlockMatch.Note}");
                ImGui.Unindent(12f);
            }

            ImGui.Indent(12f);
            var canEvictZone = this.tracker.CurrentZoneKind is HousingZoneKind.Indoor or HousingZoneKind.Outdoor;
            if (!canEvictZone)
                ImGui.BeginDisabled();

            if (ImGui.SmallButton("立即驅離"))
            {
                this.evictionService.EnqueueManualEviction(player);
            }

            if (!canEvictZone)
                ImGui.EndDisabled();

            var alreadyInGameBlacklist = IsAlreadyInGameBlacklist(player);
            if (!alreadyInGameBlacklist)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("加黑名單"))
                {
                    this.evictionService.EnqueueManualBlacklist(player);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("透過遊戲右鍵選單將此玩家加入 FFXIV 遊戲內建黑名單（全帳號封鎖）");
                }
            }

            ImGui.SameLine();
            var isAnySkipped = player.EvictionStatus is EvictionStatus.SkippedManually or EvictionStatus.SkippedNoPermission
                || player.BlacklistActionStatus is GameBlacklistActionStatus.SkippedManually or GameBlacklistActionStatus.SkippedUnavailable;
            if (isAnySkipped)
            {
                if (ImGui.SmallButton("允許重試"))
                {
                    this.evictionService.ClearSkipForPlayer(player);
                }
            }
            else
            {
                if (ImGui.SmallButton("本次略過"))
                {
                    this.evictionService.MarkManuallySkipped(player);
                }
            }

            if (player.BlockMatch.MatchedEntry != null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("移出預先名單"))
                {
                    this.preBlockService.RemoveEntry(player.BlockMatch.MatchedEntry);
                }
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("選取"))
            {
                this.tracker.TargetPlayer(player.EntityId);
            }

            ImGui.Unindent(12f);
            ImGui.PopID();
        }

        ImGui.Spacing();
    }

    private void DrawCompactView()
    {
        this.DrawCompactContextMenu();

        var useShadow = this.config.CompactNoBackground;
        var mutedColor = useShadow
            ? new Vector4(0.88f, 0.88f, 0.88f, 0.90f)
            : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];

        if (!this.tracker.IsInActiveZone)
        {
            DrawStyledText("非房屋區域（右鍵開啟選單）", mutedColor, useShadow);
            return;
        }

        var sorted = PlayerListProcessor.FilterAndSort(
            this.tracker.Players,
            string.Empty,
            this.config.SortMode,
            this.config.PinnedMarkedFirst,
            onlyBlocked: this.config.FilterOnlyBlockedPlayers,
            pinBlockedFirst: this.config.PinBlockedFirst);

        if (sorted.Count == 0)
        {
            DrawStyledText(
                this.config.FilterOnlyBlockedPlayers ? "目前屋內沒有已封鎖玩家" : "目前屋內沒有其他玩家",
                mutedColor,
                useShadow);
            return;
        }

        var drawList = ImGui.GetWindowDrawList();
        var shadowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.88f));
        var defaultTextColor = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var subTextColor = useShadow
            ? new Vector4(0.86f, 0.89f, 0.94f, 0.92f)
            : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
        var subTextColU32 = ImGui.ColorConvertFloat4ToU32(subTextColor);
        var unmarkedDotCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.75f, 0.78f, 0.82f, 0.55f));
        var rowHeight = ImGui.GetTextLineHeight() + 4f;

        if (useShadow)
        {
            ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(1f, 1f, 1f, 0.14f));
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(1f, 1f, 1f, 0.22f));
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(1f, 1f, 1f, 0.30f));
        }

        try
        {
            foreach (var player in sorted)
            {
                ImGui.PushID((int)player.EntityId);

                var rowStart = ImGui.GetCursorScreenPos();
                var availWidth = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
                var dotAreaWidth = 16f;

                // 左側標記切換圓點
                if (!player.IsLocalPlayer && !this.config.MarkAllByDefault)
                {
                    if (ImGui.InvisibleButton("##CompactMarkBtn", new Vector2(dotAreaWidth, rowHeight)))
                    {
                        this.tracker.ToggleMark(player.EntityId);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(player.IsMarked ? "點擊取消 3D 標記" : "點擊標記此玩家位置");
                    }
                }
                else
                {
                    ImGui.Dummy(new Vector2(dotAreaWidth, rowHeight));
                }

                var isMarked = this.tracker.ShouldRenderMarker(player);
                if (!player.IsLocalPlayer)
                {
                    var dotSymbol = player.IsBlocked ? "■" : (isMarked ? "●" : "○");
                    var dotColor = player.IsBlocked
                        ? ImGui.ColorConvertFloat4ToU32(this.config.BlockedHighlightColor)
                        : (player.IsTarget
                            ? ImGui.ColorConvertFloat4ToU32(this.config.TargetHighlightColor)
                            : (isMarked ? ImGui.ColorConvertFloat4ToU32(this.config.MarkerColor) : unmarkedDotCol));
                    var dotPos = new Vector2(rowStart.X + 1f, rowStart.Y + 2f);
                    if (useShadow)
                    {
                        drawList.AddText(dotPos + new Vector2(1f, 1f), shadowCol, dotSymbol);
                    }

                    drawList.AddText(dotPos, dotColor, dotSymbol);
                }

                ImGui.SameLine(0f, 2f);
                var textAreaStart = ImGui.GetCursorScreenPos();
                var selectableWidth = MathF.Max(1f, availWidth - dotAreaWidth - 2f);

                if (ImGui.Selectable("##CompactPlayerRow", player.IsTarget, ImGuiSelectableFlags.None, new Vector2(selectableWidth, rowHeight)))
                {
                    this.tracker.TargetPlayer(player.EntityId);
                }

                if (ImGui.IsItemClicked(ImGuiMouseButton.Middle) && !player.IsLocalPlayer && !this.config.MarkAllByDefault)
                {
                    this.tracker.ToggleMark(player.EntityId);
                }

                if (ImGui.IsItemHovered())
                {
                    this.DrawPlayerTooltip(player, isCompact: true);
                }

                // 組裝右側選配附註（職業 / 距離與樓層）
                var rightText = this.BuildCompactMetaText(player);
                var rightTextWidth = string.IsNullOrEmpty(rightText) ? 0f : ImGui.CalcTextSize(rightText).X + 8f;

                var baseName = this.config.ShowHomeWorld && !string.IsNullOrEmpty(player.HomeWorld)
                    ? $"{player.Name}@{player.HomeWorld}"
                    : player.Name;
                var displayName = player.IsBlocked ? $"[封] {baseName}" : baseName;

                var nameColor = player.IsBlocked
                    ? this.config.BlockedHighlightColor
                    : (player.IsTarget
                        ? this.config.TargetHighlightColor
                        : (isMarked ? this.config.MarkerColor : defaultTextColor));
                var nameColU32 = ImGui.ColorConvertFloat4ToU32(nameColor);

                var namePos = new Vector2(textAreaStart.X + 2f, textAreaStart.Y + 2f);
                var nameClipMax = new Vector2(
                    MathF.Max(namePos.X + 20f, textAreaStart.X + selectableWidth - rightTextWidth),
                    textAreaStart.Y + rowHeight);

                drawList.PushClipRect(textAreaStart, nameClipMax, true);
                if (useShadow)
                {
                    drawList.AddText(namePos + new Vector2(1f, 1f), shadowCol, displayName);
                }

                drawList.AddText(namePos, nameColU32, displayName);
                drawList.PopClipRect();

                if (!string.IsNullOrEmpty(rightText))
                {
                    var rightPos = new Vector2(
                        textAreaStart.X + selectableWidth - ImGui.CalcTextSize(rightText).X - 2f,
                        textAreaStart.Y + 2f);
                    if (rightPos.X > namePos.X + 24f)
                    {
                        if (useShadow)
                        {
                            drawList.AddText(rightPos + new Vector2(1f, 1f), shadowCol, rightText);
                        }

                        drawList.AddText(rightPos, subTextColU32, rightText);
                    }
                }

                ImGui.PopID();
            }
        }
        finally
        {
            if (useShadow)
            {
                ImGui.PopStyleColor(3);
            }
        }
    }

    private void DrawCompactContextMenu()
    {
        if (!ImGui.BeginPopupContextWindow("##CompactContextMenu", ImGuiPopupFlags.MouseButtonRight | ImGuiPopupFlags.NoOpenOverExistingPopup))
            return;

        if (ImGui.MenuItem("切換回完整模式"))
        {
            this.config.CompactMode = false;
            this.config.Save();
        }

        var noBg = this.config.CompactNoBackground;
        if (ImGui.MenuItem("無背景（透明模式）", string.Empty, noBg))
        {
            this.config.CompactNoBackground = !noBg;
            this.config.Save();
        }

        var lockWin = this.config.CompactLockWindow;
        if (ImGui.MenuItem("鎖定視窗位置與大小", string.Empty, lockWin))
        {
            this.config.CompactLockWindow = !lockWin;
            this.config.Save();
        }

        ImGui.Separator();

        var autoEvict = this.config.EnableAutoEviction;
        if (ImGui.MenuItem("啟用入屋自動驅離", string.Empty, autoEvict))
        {
            this.config.EnableAutoEviction = !autoEvict;
            this.config.Save();
        }

        var autoBlist = this.config.AutoAddPreBlockedToGameBlacklist;
        if (ImGui.MenuItem("預先名單進屋自動加入遊戲黑名單", string.Empty, autoBlist))
        {
            this.config.AutoAddPreBlockedToGameBlacklist = !autoBlist;
            this.config.Save();
        }

        var afkOnly = this.config.AutoEvictOnlyWhenAfk;
        if (ImGui.MenuItem("僅在離開（AFK）狀態自動執行", string.Empty, afkOnly))
        {
            this.config.AutoEvictOnlyWhenAfk = !afkOnly;
            this.config.Save();
        }

        var onlyBlocked = this.config.FilterOnlyBlockedPlayers;
        if (ImGui.MenuItem("僅顯示已封鎖玩家", string.Empty, onlyBlocked))
        {
            this.config.FilterOnlyBlockedPlayers = !onlyBlocked;
            this.config.Save();
        }

        ImGui.Separator();

        var showDist = this.config.CompactShowDistance;
        if (ImGui.MenuItem("顯示距離 / 樓層", string.Empty, showDist))
        {
            this.config.CompactShowDistance = !showDist;
            this.config.Save();
        }

        var showJob = this.config.CompactShowJob;
        if (ImGui.MenuItem("顯示職業縮寫", string.Empty, showJob))
        {
            this.config.CompactShowJob = !showJob;
            this.config.Save();
        }

        ImGui.Separator();

        var enterSound = this.config.EnableEnterSound;
        if (ImGui.MenuItem("進屋提示音", string.Empty, enterSound))
        {
            this.config.EnableEnterSound = !enterSound;
            this.config.Save();
        }

        if (ImGui.MenuItem("全部標記"))
        {
            this.tracker.MarkAll();
        }

        if (ImGui.MenuItem("清除標記"))
        {
            this.tracker.ClearMarks();
        }

        ImGui.Separator();

        if (ImGui.MenuItem("開啟設定..."))
        {
            this.openConfigAction();
        }

        ImGui.EndPopup();
    }

    private string BuildCompactMetaText(HousePlayerInfo player)
    {
        var showJob = this.config.CompactShowJob && !string.IsNullOrEmpty(player.JobAbbreviation);
        var showDist = this.config.CompactShowDistance;

        if (!showJob && !showDist)
            return string.Empty;

        var distText = string.Empty;
        if (showDist)
        {
            var floorIcon = player.FloorRelation switch
            {
                FloorRelation.Above => "▲",
                FloorRelation.Below => "▼",
                _ => string.Empty,
            };
            distText = $"{player.Distance:0.0}m{floorIcon}";
        }

        if (showJob && showDist)
            return $"{player.JobAbbreviation} {distText}";

        return showJob ? player.JobAbbreviation : distText;
    }

    private static void DrawStyledText(string text, Vector4 color, bool withShadow)
    {
        if (!withShadow)
        {
            ImGui.TextColored(color, text);
            return;
        }

        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text);
        var drawList = ImGui.GetWindowDrawList();
        var shadowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.88f));
        var textCol = ImGui.ColorConvertFloat4ToU32(color);

        drawList.AddText(pos + new Vector2(1f, 1f), shadowCol, text);
        drawList.AddText(pos, textCol, text);
        ImGui.Dummy(size);
    }

    private void DrawPlayerTooltip(HousePlayerInfo player, bool isCompact)
    {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(player.Name);
        if (!string.IsNullOrEmpty(player.HomeWorld))
            ImGui.TextDisabled($"伺服器：{player.HomeWorld}");
        if (!string.IsNullOrEmpty(player.JobName))
            ImGui.TextDisabled($"職業：{player.JobName} ({player.JobAbbreviation})");
        if (!string.IsNullOrEmpty(player.OnlineStatusName))
            ImGui.TextDisabled($"狀態：{player.OnlineStatusName}");
        if (player.IsBlocked)
        {
            ImGui.TextColored(this.config.BlockedHighlightColor, $"封鎖命中：{player.BlockMatch.SourceSummary}");
            if (!string.IsNullOrEmpty(player.BlockMatch.Note))
                ImGui.TextUnformatted($"封鎖備註：{player.BlockMatch.Note}");
            var evictText = FormatEvictionStatus(player.EvictionStatus);
            if (!string.IsNullOrEmpty(evictText))
                ImGui.TextDisabled($"驅離狀態：{evictText}");
            var blistText = FormatBlacklistActionStatus(player.BlacklistActionStatus);
            if (!string.IsNullOrEmpty(blistText))
                ImGui.TextDisabled($"黑名單同步：{blistText}");
        }

        ImGui.TextDisabled($"座標：({player.Position.X:0.0}, {player.Position.Y:0.0}, {player.Position.Z:0.0})");
        ImGui.TextDisabled($"距離：{player.Distance:0.1}m（高度差 {player.HeightDelta:+0.0;-0.0;0.0}m）");
        ImGui.TextDisabled(isCompact
            ? "左鍵選取目標｜中鍵或左側圓點切換標記｜右鍵開啟選單"
            : "左鍵點擊可選取為目標");
        ImGui.EndTooltip();
    }

    private void DrawToolbar()
    {
        if (ImGui.SmallButton("全部標記"))
        {
            this.tracker.MarkAll();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("清除標記"))
        {
            this.tracker.ClearMarks();
        }

        ImGui.SameLine();
        var overlayOn = this.config.EnableOverlay;
        if (ImGui.Checkbox("3D標記", ref overlayOn))
        {
            this.config.EnableOverlay = overlayOn;
            this.config.Save();
        }

        ImGui.SameLine();
        var radarOn = this.config.ShowRadar;
        if (ImGui.Checkbox("雷達", ref radarOn))
        {
            this.config.ShowRadar = radarOn;
            this.config.Save();
        }

        // 第二排：自動驅離與已封鎖玩家快速開關
        var autoEvict = this.config.EnableAutoEviction;
        if (ImGui.Checkbox("自動驅離", ref autoEvict))
        {
            this.config.EnableAutoEviction = autoEvict;
            this.config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            var mode = this.config.AutoEvictRequireManualConfirm ? "半自動（停在確認視窗）" : "全自動";
            var afkCond = this.config.AutoEvictOnlyWhenAfk ? "僅離開（AFK）狀態" : "不限在線狀態";
            ImGui.SetTooltip($"名單內玩家進屋時自動觸發驅離\n模式：{mode}\n條件：{afkCond}");
        }

        ImGui.SameLine();
        var afkOnly = this.config.AutoEvictOnlyWhenAfk;
        if (ImGui.Checkbox("僅離開時", ref afkOnly))
        {
            this.config.AutoEvictOnlyWhenAfk = afkOnly;
            this.config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"勾選後僅在自己處於「離開（AFK）」狀態時才自動驅離\n目前自己狀態：{(this.tracker.IsLocalPlayerAfk ? "離開（AFK）" : "非離開")}");
        }

        ImGui.SameLine();
        var onlyBlocked = this.config.FilterOnlyBlockedPlayers;
        if (ImGui.Checkbox("僅看已封鎖", ref onlyBlocked))
        {
            this.config.FilterOnlyBlockedPlayers = onlyBlocked;
            this.config.Save();
        }

        ImGui.SameLine();
        this.DrawAutoEvictionStatusBadge();

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.55f);
        ImGui.InputTextWithHint("##SearchPlayer", "搜尋名稱 / 職業 / 伺服器 / 備註...", ref this.searchQuery, 64);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        var sortIdx = (int)this.config.SortMode;
        if (ImGui.Combo("##SortMode", ref sortIdx, SortModeLabels, SortModeLabels.Length))
        {
            this.config.SortMode = (PlayerSortMode)sortIdx;
            this.config.Save();
        }

        ImGui.Spacing();
    }

    private void DrawAutoEvictionStatusBadge()
    {
        var evictGate = this.tracker.CurrentAutoEvictionGate;
        var blistGate = this.tracker.CurrentAutoBlacklistGate;

        if (evictGate == AutoEvictionGateResult.Allowed && blistGate == AutoEvictionGateResult.Allowed)
        {
            var label = this.config.AutoEvictRequireManualConfirm ? "[半自動:黑名單+驅離]" : "[監控:黑名單+驅離]";
            ImGui.TextColored(new Vector4(0.35f, 0.95f, 0.55f, 1.0f), label);
            return;
        }

        if (evictGate == AutoEvictionGateResult.Allowed)
        {
            var label = this.config.AutoEvictRequireManualConfirm ? "[半自動待命]" : "[監控中]";
            ImGui.TextColored(new Vector4(0.35f, 0.95f, 0.55f, 1.0f), label);
            return;
        }

        if (blistGate == AutoEvictionGateResult.Allowed)
        {
            var label = this.config.AutoEvictRequireManualConfirm ? "[半自動:加黑名單]" : "[監控:加黑名單]";
            ImGui.TextColored(new Vector4(0.35f, 0.95f, 0.55f, 1.0f), label);
            return;
        }

        if (evictGate == AutoEvictionGateResult.NotAfk || blistGate == AutoEvictionGateResult.NotAfk)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.80f, 0.30f, 1.0f), "[待命:非離開]");
            return;
        }

        if (evictGate == AutoEvictionGateResult.ZoneNotAllowed || blistGate == AutoEvictionGateResult.ZoneNotAllowed)
        {
            ImGui.TextDisabled("[此區不執行]");
        }
    }

    private void DrawPlayerTable()
    {
        var sorted = PlayerListProcessor.FilterAndSort(
            this.tracker.Players,
            this.searchQuery,
            this.config.SortMode,
            this.config.PinnedMarkedFirst,
            onlyBlocked: this.config.FilterOnlyBlockedPlayers,
            pinBlockedFirst: this.config.PinBlockedFirst);

        if (sorted.Count == 0)
        {
            if (this.config.FilterOnlyBlockedPlayers)
                ImGui.TextDisabled("目前屋內沒有符合封鎖名單的玩家。");
            else
                ImGui.TextDisabled(string.IsNullOrWhiteSpace(this.searchQuery)
                    ? "目前屋內沒有其他玩家。"
                    : "找不到符合搜尋條件的玩家。");
            return;
        }

        var columnCount = 4 + (this.config.ShowJob ? 1 : 0) + (this.config.ShowCoordinates ? 1 : 0);
        var tableFlags = ImGuiTableFlags.BordersInnerH
            | ImGuiTableFlags.RowBg
            | ImGuiTableFlags.Resizable
            | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.SizingStretchProp;

        if (!ImGui.BeginTable("##HousePlayersTable", columnCount, tableFlags))
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("標記", ImGuiTableColumnFlags.WidthFixed, 42f);
        ImGui.TableSetupColumn("玩家名稱", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        if (this.config.ShowJob)
            ImGui.TableSetupColumn("職業", ImGuiTableColumnFlags.WidthFixed, 52f);
        ImGui.TableSetupColumn("距離 / 樓層", ImGuiTableColumnFlags.WidthFixed, 102f);
        if (this.config.ShowCoordinates)
            ImGui.TableSetupColumn("座標 (X, Y, Z)", ImGuiTableColumnFlags.WidthFixed, 118f);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 118f);
        ImGui.TableHeadersRow();

        var canEvictZone = this.tracker.CurrentZoneKind is HousingZoneKind.Indoor or HousingZoneKind.Outdoor;

        foreach (var player in sorted)
        {
            ImGui.TableNextRow();
            ImGui.PushID((int)player.EntityId);

            // 欄位 1：位置標記切換
            ImGui.TableNextColumn();
            if (player.IsLocalPlayer)
            {
                ImGui.TextDisabled("自己");
            }
            else if (this.config.MarkAllByDefault || (player.IsBlocked && this.config.AutoMarkBlockedPlayers))
            {
                var always = true;
                ImGui.BeginDisabled();
                ImGui.Checkbox("##MarkAllLocked", ref always);
                ImGui.EndDisabled();
            }
            else
            {
                var marked = player.IsMarked;
                if (ImGui.Checkbox("##MarkToggle", ref marked))
                {
                    this.tracker.SetMark(player.EntityId, marked);
                }
            }

            // 欄位 2：玩家名稱（點擊選取目標）
            ImGui.TableNextColumn();
            var baseName = this.config.ShowHomeWorld && !string.IsNullOrEmpty(player.HomeWorld)
                ? $"{player.Name}@{player.HomeWorld}"
                : player.Name;
            var displayName = player.IsBlocked ? $"[封] {baseName}" : baseName;

            var pushedColor = false;
            if (player.IsBlocked)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, this.config.BlockedHighlightColor);
                pushedColor = true;
            }
            else if (player.IsTarget)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, this.config.TargetHighlightColor);
                pushedColor = true;
            }
            else if (this.tracker.ShouldRenderMarker(player))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, this.config.MarkerColor);
                pushedColor = true;
            }

            if (ImGui.Selectable(displayName, player.IsTarget))
            {
                this.tracker.TargetPlayer(player.EntityId);
            }

            if (pushedColor)
            {
                ImGui.PopStyleColor();
            }

            if (ImGui.IsItemHovered())
            {
                this.DrawPlayerTooltip(player, isCompact: false);
            }

            // 欄位 3：職業（選填）
            if (this.config.ShowJob)
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(string.IsNullOrEmpty(player.JobAbbreviation) ? "-" : player.JobAbbreviation);
            }

            // 欄位 4：距離與樓層差
            ImGui.TableNextColumn();
            var floorTag = player.FloorRelation switch
            {
                FloorRelation.Above => " ▲樓上",
                FloorRelation.Below => " ▼樓下",
                _ => " 同層",
            };
            ImGui.TextUnformatted($"{player.Distance:0.1}m{floorTag}");

            // 欄位 5：座標（選填）
            if (this.config.ShowCoordinates)
            {
                ImGui.TableNextColumn();
                ImGui.TextDisabled($"{player.Position.X:0.0}, {player.Position.Y:0.0}, {player.Position.Z:0.0}");
            }

            // 欄位 6：快速操作（選取 / 加入封鎖或立即驅離）
            ImGui.TableNextColumn();
            if (ImGui.SmallButton("選"))
            {
                this.tracker.TargetPlayer(player.EntityId);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("選取為遊戲目標");

            if (!player.IsLocalPlayer)
            {
                var alreadyInGameBlacklist = IsAlreadyInGameBlacklist(player);
                ImGui.SameLine();
                if (!player.BlockMatch.IsCustomPreBlocked)
                {
                    if (ImGui.SmallButton("封"))
                    {
                        this.quickBlockEntityId = player.EntityId;
                        this.quickBlockName = player.Name;
                        this.quickBlockWorld = player.HomeWorld;
                        this.quickBlockRestrictWorld = !string.IsNullOrWhiteSpace(player.HomeWorld);
                        this.quickBlockAlreadyInGameBlacklist = alreadyInGameBlacklist;
                        this.quickBlockNote = string.Empty;
                        this.openQuickBlockPopup = true;
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("加入預先封鎖名單（可填寫備註並選擇同時加入遊戲黑名單）");
                }
                else
                {
                    if (ImGui.SmallButton("解"))
                    {
                        if (player.BlockMatch.MatchedEntry != null)
                        {
                            this.preBlockService.RemoveEntry(player.BlockMatch.MatchedEntry);
                        }
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("從自訂預先封鎖名單移除");

                    if (!alreadyInGameBlacklist)
                    {
                        ImGui.SameLine();
                        if (ImGui.SmallButton("黑"))
                        {
                            this.evictionService.EnqueueManualBlacklist(player);
                        }

                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip("將此玩家加入遊戲內建黑名單（全帳號封鎖）");
                    }
                }

                if (canEvictZone)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton("驅"))
                    {
                        this.evictionService.EnqueueManualEviction(player);
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("立即對此玩家執行房屋驅離");
                }
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawQuickBlockPopup()
    {
        if (this.openQuickBlockPopup)
        {
            ImGui.OpenPopup("加入預先封鎖名單###QuickPreBlockPopup");
            this.openQuickBlockPopup = false;
        }

        var open = true;
        if (!ImGui.BeginPopupModal("加入預先封鎖名單###QuickPreBlockPopup", ref open, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.TextUnformatted($"玩家：{this.quickBlockName}");
        if (!string.IsNullOrWhiteSpace(this.quickBlockWorld))
        {
            ImGui.Checkbox($"限定伺服器（{this.quickBlockWorld}）", ref this.quickBlockRestrictWorld);
        }

        if (this.quickBlockAlreadyInGameBlacklist)
        {
            ImGui.TextDisabled("（此玩家已在遊戲內建黑名單中）");
        }
        else
        {
            var alsoAddBlist = this.config.QuickBlockAlsoAddGameBlacklist;
            if (ImGui.Checkbox("同時加入遊戲內建黑名單（全帳號封鎖）", ref alsoAddBlist))
            {
                this.config.QuickBlockAlsoAddGameBlacklist = alsoAddBlist;
                this.config.Save();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("勾選後會透過遊戲右鍵選單將該玩家同步加入 FFXIV 黑名單（上限 200 人）。\n若同時啟用自動驅離，會先完成加入黑名單再執行驅離。");
            }
        }

        ImGui.SetNextItemWidth(280f);
        ImGui.InputTextWithHint("備註", "選填封鎖原因或對象說明...", ref this.quickBlockNote, 128);

        ImGui.Spacing();
        if (ImGui.Button("加入預先封鎖名單", new Vector2(145f, 0f)))
        {
            var world = this.quickBlockRestrictWorld ? this.quickBlockWorld : string.Empty;
            this.preBlockService.AddOrUpdate(this.quickBlockName, world, this.quickBlockNote);

            if (!this.quickBlockAlreadyInGameBlacklist && this.config.QuickBlockAlsoAddGameBlacklist)
            {
                var targetPlayer = this.tracker.Players.FirstOrDefault(p => !p.IsLocalPlayer && p.EntityId == this.quickBlockEntityId)
                    ?? this.tracker.FindPlayerByName(this.quickBlockName);
                if (targetPlayer != null)
                {
                    this.evictionService.EnqueueManualBlacklist(targetPlayer);
                }
            }

            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("取消", new Vector2(80f, 0f)))
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private static bool IsAlreadyInGameBlacklist(HousePlayerInfo player) =>
        player.BlockMatch.IsGameBlacklisted || player.BlacklistActionStatus == GameBlacklistActionStatus.AlreadyBlacklisted;

    private static string FormatEvictionStatus(EvictionStatus status) => status switch
    {
        EvictionStatus.Queued => "排隊驅離中",
        EvictionStatus.InProgress => "正在執行驅離...",
        EvictionStatus.AwaitingManualConfirm => "等待手動確認",
        EvictionStatus.Succeeded => "已送出驅離",
        EvictionStatus.CoolingDown => "冷卻中",
        EvictionStatus.SkippedNoPermission => "略過（無權限/已達上限）",
        EvictionStatus.SkippedManually => "已手動略過",
        EvictionStatus.WaitingForAfk => "待命（非離開狀態）",
        _ => string.Empty,
    };

    private static string FormatBlacklistActionStatus(GameBlacklistActionStatus status) => status switch
    {
        GameBlacklistActionStatus.Queued => "排隊加黑名單",
        GameBlacklistActionStatus.InProgress => "正在加入黑名單...",
        GameBlacklistActionStatus.AwaitingManualConfirm => "黑名單待確認",
        GameBlacklistActionStatus.Succeeded => "已送出加黑名單",
        GameBlacklistActionStatus.CoolingDown => "黑名單冷卻中",
        GameBlacklistActionStatus.SkippedUnavailable => "略過（無法加黑名單）",
        GameBlacklistActionStatus.SkippedManually => "黑名單已手動略過",
        GameBlacklistActionStatus.WaitingForAfk => "黑名單待命（非離開）",
        _ => string.Empty,
    };
}
