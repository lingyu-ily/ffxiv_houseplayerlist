using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HousePlayerList.Core;
using HousePlayerList.Models;

namespace HousePlayerList.Services;

/// <summary>於主視窗內繪製 2D 房屋平面雷達圖。</summary>
public sealed class RadarRenderer
{
    private readonly Configuration config;
    private readonly HousingTrackerService tracker;

    public RadarRenderer(Configuration config, HousingTrackerService tracker)
    {
        this.config = config;
        this.tracker = tracker;
    }

    public void Draw()
    {
        var size = Math.Clamp(this.config.RadarSize, 120f, 360f);
        var radius = (size * 0.5f) - 10f;
        var availWidth = ImGui.GetContentRegionAvail().X;
        var offsetX = MathF.Max(0f, (availWidth - size) * 0.5f);
        if (offsetX > 0f)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offsetX);
        }

        var origin = ImGui.GetCursorScreenPos();
        var center = origin + new Vector2(size * 0.5f, size * 0.5f);
        var drawList = ImGui.GetWindowDrawList();

        // 佔位元件讓 ImGui 正確推進版面，並支援滑鼠互動 Tooltip
        ImGui.InvisibleButton("##HouseRadarCanvas", new Vector2(size, size));

        var bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.10f, 0.14f, 0.90f));
        var borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.45f, 0.58f, 0.85f));
        var gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.45f, 0.58f, 0.28f));
        var northCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.42f, 0.42f, 0.95f));
        var selfCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 1.00f, 0.55f, 1.00f));
        var normalPlayerCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.85f, 0.90f, 0.96f, 0.92f));
        var markedCol = ImGui.ColorConvertFloat4ToU32(this.config.MarkerColor);
        var targetCol = ImGui.ColorConvertFloat4ToU32(this.config.TargetHighlightColor);
        var blockedCol = ImGui.ColorConvertFloat4ToU32(this.config.BlockedHighlightColor);
        var shadowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.85f));

        // 雷達圓底與距離同心圓
        drawList.AddCircleFilled(center, radius, bgCol, 48);
        drawList.AddCircle(center, radius, borderCol, 48, 1.5f);
        drawList.AddCircle(center, radius * 0.5f, gridCol, 36, 1.0f);
        drawList.AddLine(center - new Vector2(radius, 0), center + new Vector2(radius, 0), gridCol, 1.0f);
        drawList.AddLine(center - new Vector2(0, radius), center + new Vector2(0, radius), gridCol, 1.0f);

        var cameraBasis = this.tracker.GetCameraBasis();
        var cameraForward = cameraBasis.IsValid ? cameraBasis.Forward : new Vector3(0f, 0f, -1f);

        // 北方指示 N
        var northDir = SpatialMath.ComputeRadarNorthDirection(cameraForward, this.config.RadarRotateWithCamera);
        var northPos = center + (northDir * (radius - 9f));
        var nTextSize = ImGui.CalcTextSize("N");
        drawList.AddText(northPos - (nTextSize * 0.5f), northCol, "N");

        // 繪製所有玩家點位
        var localPos = this.tracker.LocalPlayerPosition;
        var range = Math.Clamp(this.config.RadarRange, 5f, 80f);

        foreach (var player in this.tracker.Players)
        {
            if (player.IsLocalPlayer)
                continue;

            var proj = SpatialMath.ProjectToRadar(
                localPos,
                player.Position,
                cameraForward,
                this.config.RadarRotateWithCamera,
                range,
                radius - 6f);

            var dotPos = center + proj.Offset;
            var isHighlighted = this.tracker.ShouldRenderMarker(player);
            var col = player.IsBlocked
                ? blockedCol
                : (player.IsTarget ? targetCol : (isHighlighted ? markedCol : normalPlayerCol));
            var dotSize = player.IsBlocked || isHighlighted || player.IsTarget ? 5.0f : 3.8f;

            if (player.IsBlocked || isHighlighted || player.IsTarget)
            {
                drawList.AddCircle(dotPos, dotSize + 3.0f, col, 16, 1.5f);
            }

            DrawFloorShape(drawList, dotPos, dotSize, player.FloorRelation, col);

            if (this.config.ShowRadarLabelsForMarked && (player.IsBlocked || isHighlighted || player.IsTarget))
            {
                var labelPos = dotPos + new Vector2(7f, -7f);
                var labelText = player.IsBlocked ? $"[封] {player.Name}" : player.Name;
                drawList.AddText(labelPos + new Vector2(1f, 1f), shadowCol, labelText);
                drawList.AddText(labelPos, col, labelText);
            }
        }

        // 本地玩家中心三角形（若跟隨鏡頭旋轉則永遠朝上；若北方朝上則依鏡頭方向旋轉）
        var selfTipDir = this.config.RadarRotateWithCamera
            ? new Vector2(0f, -1f)
            : SpatialMath.NormalizeHorizontal(cameraForward);
        var selfRightDir = new Vector2(-selfTipDir.Y, selfTipDir.X);
        var pTip = center + (selfTipDir * 6.5f);
        var pLeft = center - (selfTipDir * 4.5f) - (selfRightDir * 4.5f);
        var pRight = center - (selfTipDir * 4.5f) + (selfRightDir * 4.5f);
        drawList.AddTriangleFilled(pTip, pLeft, pRight, selfCol);

        // 底部比例尺與圖例文字
        var legend = $"半徑 {range:0}m | ●同層 ▲樓上 ▼樓下";
        var legendSize = ImGui.CalcTextSize(legend);
        var legendOffset = MathF.Max(0f, (availWidth - legendSize.X) * 0.5f);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + legendOffset);
        ImGui.TextDisabled(legend);
    }

    private static void DrawFloorShape(
        ImDrawListPtr drawList,
        Vector2 pos,
        float size,
        FloorRelation relation,
        uint color)
    {
        switch (relation)
        {
            case FloorRelation.Above:
                drawList.AddTriangleFilled(
                    new Vector2(pos.X, pos.Y - size),
                    new Vector2(pos.X - size, pos.Y + size * 0.85f),
                    new Vector2(pos.X + size, pos.Y + size * 0.85f),
                    color);
                break;

            case FloorRelation.Below:
                drawList.AddTriangleFilled(
                    new Vector2(pos.X, pos.Y + size),
                    new Vector2(pos.X - size, pos.Y - size * 0.85f),
                    new Vector2(pos.X + size, pos.Y - size * 0.85f),
                    color);
                break;

            default:
                drawList.AddCircleFilled(pos, size, color, 12);
                break;
        }
    }
}
