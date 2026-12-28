using System;
using System.Numerics;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>2D 雷達座標投影結果。</summary>
public readonly record struct RadarProjection(Vector2 Offset, bool IsClamped);

/// <summary>螢幕外目標的方向指示器計算結果。</summary>
public readonly record struct OffscreenIndicator(Vector2 Position, Vector2 Direction, float AngleRadians);

/// <summary>純數學空間投影與幾何計算（不依賴遊戲執行期）。</summary>
public static class SpatialMath
{
    /// <summary>計算兩點之間的 3D 歐氏距離（公尺 / yalm）。</summary>
    public static float ComputeDistance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

    /// <summary>依據 Y 軸高度差判斷目標位於同層、樓上或樓下。</summary>
    public static FloorRelation ClassifyFloor(float deltaY, float threshold)
    {
        var safeThreshold = MathF.Max(0.1f, threshold);
        if (deltaY >= safeThreshold)
            return FloorRelation.Above;
        if (deltaY <= -safeThreshold)
            return FloorRelation.Below;
        return FloorRelation.Same;
    }

    /// <summary>
    /// 將目標世界座標投影至 2D 雷達平面偏移量（以本地玩家為圓心）。
    /// FFXIV 座標系：+X 東、+Y 上、+Z 南（-Z 北）。
    /// 螢幕座標系：+X 右、+Y 下（-Y 上）。
    /// </summary>
    public static RadarProjection ProjectToRadar(
        Vector3 localPos,
        Vector3 targetPos,
        Vector3 cameraForward,
        bool rotateWithCamera,
        float maxRange,
        float radarRadius)
    {
        var safeRange = MathF.Max(1.0f, maxRange);
        var safeRadius = MathF.Max(1.0f, radarRadius);

        var deltaXZ = new Vector2(targetPos.X - localPos.X, targetPos.Z - localPos.Z);
        Vector2 radarVector;

        if (rotateWithCamera)
        {
            var fwdXZ = NormalizeHorizontal(cameraForward);
            // FFXIV 右手系 (forward × up) 對應水平右側向量為 (-fwd.Z, fwd.X)
            var rightXZ = new Vector2(-fwdXZ.Y, fwdXZ.X);
            var rx = Vector2.Dot(deltaXZ, rightXZ);
            var ry = -Vector2.Dot(deltaXZ, fwdXZ);
            radarVector = new Vector2(rx, ry);
        }
        else
        {
            // 北方朝上：+X(東) -> +ScreenX(右)，-Z(北) -> -ScreenY(上)
            radarVector = deltaXZ;
        }

        var normalized = radarVector / safeRange;
        var len = normalized.Length();
        var clamped = len > 1.0f;
        if (clamped)
        {
            normalized /= len;
        }

        return new RadarProjection(normalized * safeRadius, clamped);
    }

    /// <summary>計算雷達上北方（N）的單位方向向量（螢幕座標系：+X 右、+Y 下）。</summary>
    public static Vector2 ComputeRadarNorthDirection(Vector3 cameraForward, bool rotateWithCamera)
    {
        if (!rotateWithCamera)
            return new Vector2(0f, -1f);

        var fwdXZ = NormalizeHorizontal(cameraForward);
        // 世界北方為 (0, -1)，投影至 (rightXZ, -fwdXZ)
        return new Vector2(-fwdXZ.X, fwdXZ.Y);
    }

    /// <summary>計算位在畫面外或鏡頭後方目標的螢幕邊緣指示器位置與方向。</summary>
    public static OffscreenIndicator ComputeOffscreenIndicator(
        Vector2 screenSize,
        Vector3 cameraPos,
        Vector3 cameraForward,
        Vector3 cameraRight,
        Vector3 cameraUp,
        Vector3 targetPos,
        float edgePadding)
    {
        var safeWidth = MathF.Max(10f, screenSize.X);
        var safeHeight = MathF.Max(10f, screenSize.Y);
        var center = new Vector2(safeWidth * 0.5f, safeHeight * 0.5f);

        var toTarget = targetPos - cameraPos;
        var sx = Vector3.Dot(toTarget, cameraRight);
        var sy = -Vector3.Dot(toTarget, cameraUp);

        var dir = new Vector2(sx, sy);
        if (dir.LengthSquared() < 1e-6f)
        {
            // 目標幾乎在正後方或與相機重合時，預設指向畫面下方
            dir = new Vector2(0f, 1f);
        }
        else
        {
            dir = Vector2.Normalize(dir);
        }

        var maxPadX = MathF.Max(0f, center.X - 4f);
        var maxPadY = MathF.Max(0f, center.Y - 4f);
        var padX = Math.Clamp(edgePadding, 0f, maxPadX);
        var padY = Math.Clamp(edgePadding, 0f, maxPadY);

        var halfW = MathF.Max(1f, center.X - padX);
        var halfH = MathF.Max(1f, center.Y - padY);

        var tx = MathF.Abs(dir.X) > 1e-5f ? halfW / MathF.Abs(dir.X) : float.MaxValue;
        var ty = MathF.Abs(dir.Y) > 1e-5f ? halfH / MathF.Abs(dir.Y) : float.MaxValue;
        var t = MathF.Min(tx, ty);

        var pos = center + (dir * t);
        var angle = MathF.Atan2(dir.Y, dir.X);
        return new OffscreenIndicator(pos, dir, angle);
    }

    /// <summary>從相機前方向量取得水平面單位向量，若接近垂直則回退至北方 (0, -1)。</summary>
    public static Vector2 NormalizeHorizontal(Vector3 forward)
    {
        var xz = new Vector2(forward.X, forward.Z);
        if (xz.LengthSquared() < 1e-6f)
            return new Vector2(0f, -1f);
        return Vector2.Normalize(xz);
    }
}
