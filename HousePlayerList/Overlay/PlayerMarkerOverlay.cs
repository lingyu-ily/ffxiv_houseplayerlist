using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using HousePlayerList.Core;
using HousePlayerList.Models;
using HousePlayerList.Services;

namespace HousePlayerList.Overlay;

/// <summary>在 3D 遊戲畫面上繪製被標記玩家的位置指示、導引線與螢幕外方向箭頭。</summary>
public sealed class PlayerMarkerOverlay
{
    private readonly IGameGui gameGui;
    private readonly Configuration config;
    private readonly HousingTrackerService tracker;

    public PlayerMarkerOverlay(
        IGameGui gameGui,
        Configuration config,
        HousingTrackerService tracker)
    {
        this.gameGui = gameGui;
        this.config = config;
        this.tracker = tracker;
    }

    public void Draw()
    {
        if (!this.config.EnableOverlay || !this.tracker.IsInActiveZone)
            return;

        var players = this.tracker.Players;
        if (players.Count == 0)
            return;

        var viewport = ImGui.GetMainViewport();
        var vpPos = viewport.Pos;
        var vpSize = viewport.Size;
        if (vpSize.X <= 1f || vpSize.Y <= 1f)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var cameraBasis = this.tracker.GetCameraBasis();

        var hasLocalScreen = this.gameGui.WorldToScreen(
            this.tracker.LocalPlayerPosition + new Vector3(0f, 1.0f, 0f),
            out var localScreenPos);
        var tracerStart = hasLocalScreen
            ? localScreenPos
            : vpPos + new Vector2(vpSize.X * 0.5f, vpSize.Y * 0.88f);

        var markerCol = ImGui.ColorConvertFloat4ToU32(this.config.MarkerColor);
        var targetCol = ImGui.ColorConvertFloat4ToU32(this.config.TargetHighlightColor);
        var blockedCol = ImGui.ColorConvertFloat4ToU32(this.config.BlockedHighlightColor);
        var tracerCol = ImGui.ColorConvertFloat4ToU32(this.config.TracerColor);
        var bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.07f, 0.11f, 0.78f));
        var textCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.98f));

        foreach (var player in players)
        {
            if (!this.tracker.ShouldRenderMarker(player))
                continue;

            var color = player.IsBlocked
                ? blockedCol
                : (player.IsTarget ? targetCol : markerCol);
            var feetWorld = player.Position;
            var headWorld = feetWorld + new Vector3(0f, this.config.MarkerHeightOffset, 0f);

            var headOnScreen = this.gameGui.WorldToScreen(headWorld, out var headScreen);
            var isWithinViewport = headOnScreen
                && headScreen.X >= vpPos.X && headScreen.X <= vpPos.X + vpSize.X
                && headScreen.Y >= vpPos.Y && headScreen.Y <= vpPos.Y + vpSize.Y;

            if (isWithinViewport)
            {
                if (this.config.ShowVerticalBeam && this.gameGui.WorldToScreen(feetWorld, out var feetScreen))
                {
                    var beamColor = WithAlpha(color, 0.55f);
                    drawList.AddLine(feetScreen, headScreen, beamColor, 2.0f);
                    drawList.AddCircle(feetScreen, 5.5f, beamColor, 16, 1.5f);
                }

                if (this.config.ShowTracerLine)
                {
                    var lineCol = player.IsBlocked
                        ? WithAlpha(blockedCol, 0.72f)
                        : (player.IsTarget ? WithAlpha(targetCol, 0.65f) : tracerCol);
                    drawList.AddLine(tracerStart, headScreen, lineCol, 1.5f);
                }

                // 頭頂菱形標記
                DrawDiamond(drawList, headScreen, 7.5f, color, bgCol);

                if (this.config.ShowMarkerLabel)
                {
                    var label = this.BuildMarkerLabel(player);
                    DrawTag(drawList, headScreen + new Vector2(0f, -14f), label, bgCol, color, textCol);
                }
            }
            else if (this.config.ShowOffscreenArrow && cameraBasis.IsValid)
            {
                var indicator = SpatialMath.ComputeOffscreenIndicator(
                    vpSize,
                    cameraBasis.Position,
                    cameraBasis.Forward,
                    cameraBasis.Right,
                    cameraBasis.Up,
                    headWorld,
                    this.config.OffscreenEdgePadding);

                var edgePos = vpPos + indicator.Position;
                DrawArrow(drawList, edgePos, indicator.Direction, 11f, color, bgCol);

                if (this.config.ShowMarkerLabel)
                {
                    var label = this.BuildMarkerLabel(player);
                    // 標籤往螢幕中心微移，避免超出視窗邊緣
                    var inward = -indicator.Direction * 24f;
                    DrawTag(drawList, edgePos + inward, label, bgCol, color, textCol);
                }
            }
        }
    }

    private string BuildMarkerLabel(HousePlayerInfo player)
    {
        var label = player.IsBlocked ? $"[封鎖] {player.Name}" : player.Name;
        if (this.config.ShowDistanceOnMarker)
        {
            label += $" ({player.Distance:0.0}m)";
        }

        if (this.config.ShowFloorHintOnMarker)
        {
            label += player.FloorRelation switch
            {
                FloorRelation.Above => " ▲樓上",
                FloorRelation.Below => " ▼樓下",
                _ => string.Empty,
            };
        }

        return label;
    }

    private static void DrawDiamond(ImDrawListPtr drawList, Vector2 center, float r, uint fillCol, uint outlineCol)
    {
        var top = new Vector2(center.X, center.Y - r);
        var right = new Vector2(center.X + r, center.Y);
        var bottom = new Vector2(center.X, center.Y + r);
        var left = new Vector2(center.X - r, center.Y);

        drawList.AddQuadFilled(top, right, bottom, left, fillCol);
        drawList.AddQuad(top, right, bottom, left, outlineCol, 1.5f);
    }

    private static void DrawArrow(
        ImDrawListPtr drawList,
        Vector2 tipAnchor,
        Vector2 dir,
        float size,
        uint fillCol,
        uint outlineCol)
    {
        var perp = new Vector2(-dir.Y, dir.X);
        var tip = tipAnchor + (dir * size);
        var backLeft = tipAnchor - (dir * (size * 0.65f)) + (perp * (size * 0.65f));
        var backRight = tipAnchor - (dir * (size * 0.65f)) - (perp * (size * 0.65f));

        drawList.AddTriangleFilled(tip, backLeft, backRight, fillCol);
        drawList.AddTriangle(tip, backLeft, backRight, outlineCol, 1.5f);
    }

    private static void DrawTag(
        ImDrawListPtr drawList,
        Vector2 anchorBottomCenter,
        string text,
        uint bgCol,
        uint borderCol,
        uint textCol)
    {
        var textSize = ImGui.CalcTextSize(text);
        var pad = new Vector2(6f, 3f);
        var boxMin = new Vector2(
            anchorBottomCenter.X - (textSize.X * 0.5f) - pad.X,
            anchorBottomCenter.Y - textSize.Y - (pad.Y * 2f));
        var boxMax = new Vector2(
            anchorBottomCenter.X + (textSize.X * 0.5f) + pad.X,
            anchorBottomCenter.Y);

        drawList.AddRectFilled(boxMin, boxMax, bgCol, 4f);
        drawList.AddRect(boxMin, boxMax, borderCol, 4f, ImDrawFlags.None, 1.2f);
        drawList.AddText(boxMin + pad, textCol, text);
    }

    private static uint WithAlpha(uint rgbaU32, float alpha)
    {
        var vec = ImGui.ColorConvertU32ToFloat4(rgbaU32);
        vec.W = Math.Clamp(alpha, 0f, 1f);
        return ImGui.ColorConvertFloat4ToU32(vec);
    }
}
