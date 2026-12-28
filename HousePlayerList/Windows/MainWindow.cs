using System;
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
    private readonly Action openConfigAction;

    private string searchQuery = string.Empty;

    public MainWindow(
        Configuration config,
        HousingTrackerService tracker,
        RadarRenderer radarRenderer,
        Action openConfigAction)
        : base("房屋玩家列表###HousePlayerListMain")
    {
        this.config = config;
        this.tracker = tracker;
        this.radarRenderer = radarRenderer;
        this.openConfigAction = openConfigAction;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360, 280),
            MaximumSize = new Vector2(900, 1200),
        };
        this.Size = new Vector2(430, 520);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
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

        if (this.config.ShowRadar)
        {
            if (ImGui.CollapsingHeader("2D 房屋平面雷達", ImGuiTreeNodeFlags.DefaultOpen))
            {
                this.radarRenderer.Draw();
                ImGui.Spacing();
            }
        }

        this.DrawPlayerTable();
    }

    private void DrawHeaderBar()
    {
        var zoneColor = this.tracker.IsInActiveZone
            ? new Vector4(0.30f, 0.92f, 0.55f, 1.0f)
            : new Vector4(0.75f, 0.75f, 0.75f, 1.0f);

        ImGui.TextColored(zoneColor, $"● {this.tracker.CurrentZoneDisplayName}");
        ImGui.SameLine();
        ImGui.TextDisabled($"| 屋內人數：{this.tracker.Players.Count}  已標記：{(this.config.MarkAllByDefault ? "全部" : this.tracker.MarkedCount.ToString())}");

        var buttonWidth = 52f;
        var rightAlign = ImGui.GetWindowContentRegionMax().X - buttonWidth;
        if (rightAlign > ImGui.GetCursorPosX())
        {
            ImGui.SameLine(rightAlign);
        }
        else
        {
            ImGui.SameLine();
        }

        if (ImGui.SmallButton("設定"))
        {
            this.openConfigAction();
        }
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

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.55f);
        ImGui.InputTextWithHint("##SearchPlayer", "搜尋名稱 / 職業 / 伺服器...", ref this.searchQuery, 64);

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

    private void DrawPlayerTable()
    {
        var sorted = PlayerListProcessor.FilterAndSort(
            this.tracker.Players,
            this.searchQuery,
            this.config.SortMode,
            this.config.PinnedMarkedFirst);

        if (sorted.Count == 0)
        {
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
        ImGui.TableSetupColumn("距離 / 樓層", ImGuiTableColumnFlags.WidthFixed, 108f);
        if (this.config.ShowCoordinates)
            ImGui.TableSetupColumn("座標 (X, Y, Z)", ImGuiTableColumnFlags.WidthFixed, 120f);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 54f);
        ImGui.TableHeadersRow();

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
            else if (this.config.MarkAllByDefault)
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
            var displayName = this.config.ShowHomeWorld && !string.IsNullOrEmpty(player.HomeWorld)
                ? $"{player.Name}@{player.HomeWorld}"
                : player.Name;

            var pushedColor = false;
            if (player.IsTarget)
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
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(player.Name);
                if (!string.IsNullOrEmpty(player.HomeWorld))
                    ImGui.TextDisabled($"伺服器：{player.HomeWorld}");
                if (!string.IsNullOrEmpty(player.JobName))
                    ImGui.TextDisabled($"職業：{player.JobName} ({player.JobAbbreviation})");
                if (!string.IsNullOrEmpty(player.OnlineStatusName))
                    ImGui.TextDisabled($"狀態：{player.OnlineStatusName}");
                ImGui.TextDisabled($"座標：({player.Position.X:0.0}, {player.Position.Y:0.0}, {player.Position.Z:0.0})");
                ImGui.TextDisabled($"距離：{player.Distance:0.1}m（高度差 {player.HeightDelta:+0.0;-0.0;0.0}m）");
                ImGui.TextDisabled("左鍵點擊可選取為目標");
                ImGui.EndTooltip();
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

            // 欄位 6：選取目標按鈕
            ImGui.TableNextColumn();
            if (ImGui.SmallButton("選取"))
            {
                this.tracker.TargetPlayer(player.EntityId);
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }
}
