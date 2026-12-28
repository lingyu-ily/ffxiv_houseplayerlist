using System;
using System.Numerics;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class SpatialMathTests
{
    [Fact]
    public void ClassifyFloor_ReturnsExpectedRelation()
    {
        Assert.Equal(FloorRelation.Same, SpatialMath.ClassifyFloor(0.0f, 2.5f));
        Assert.Equal(FloorRelation.Same, SpatialMath.ClassifyFloor(2.49f, 2.5f));
        Assert.Equal(FloorRelation.Above, SpatialMath.ClassifyFloor(2.5f, 2.5f));
        Assert.Equal(FloorRelation.Below, SpatialMath.ClassifyFloor(-2.5f, 2.5f));
    }

    [Fact]
    public void ProjectToRadar_NorthUp_MapsCardinalDirectionsCorrectly()
    {
        var local = new Vector3(0f, 0f, 0f);
        var forward = new Vector3(0f, 0f, -1f);

        // 北方 (-Z) -> 螢幕上方 (-Y)
        var north = SpatialMath.ProjectToRadar(local, new Vector3(0f, 0f, -10f), forward, false, 20f, 100f);
        Assert.False(north.IsClamped);
        Assert.InRange(north.Offset.X, -0.01f, 0.01f);
        Assert.InRange(north.Offset.Y, -50.01f, -49.99f);

        // 東方 (+X) -> 螢幕右側 (+X)
        var east = SpatialMath.ProjectToRadar(local, new Vector3(10f, 0f, 0f), forward, false, 20f, 100f);
        Assert.InRange(east.Offset.X, 49.99f, 50.01f);
        Assert.InRange(east.Offset.Y, -0.01f, 0.01f);
    }

    [Fact]
    public void ProjectToRadar_RotateWithCamera_FacingEast_PlacesEastAtTopAndNorthAtLeft()
    {
        var local = Vector3.Zero;
        var cameraForwardEast = new Vector3(1f, 0f, 0f);

        // 目標在東方（鏡頭正前方）-> 應位於雷達上方 (-Y)
        var ahead = SpatialMath.ProjectToRadar(local, new Vector3(10f, 0f, 0f), cameraForwardEast, true, 20f, 100f);
        Assert.InRange(ahead.Offset.X, -0.01f, 0.01f);
        Assert.InRange(ahead.Offset.Y, -50.01f, -49.99f);

        // 目標在北方（面東時在左手邊）-> 應位於雷達左側 (-X)
        var left = SpatialMath.ProjectToRadar(local, new Vector3(0f, 0f, -10f), cameraForwardEast, true, 20f, 100f);
        Assert.InRange(left.Offset.X, -50.01f, -49.99f);
        Assert.InRange(left.Offset.Y, -0.01f, 0.01f);

        // 北方指示向量 N 應指向左側 (-1, 0)
        var northDir = SpatialMath.ComputeRadarNorthDirection(cameraForwardEast, true);
        Assert.InRange(northDir.X, -1.01f, -0.99f);
        Assert.InRange(northDir.Y, -0.01f, 0.01f);
    }

    [Fact]
    public void ProjectToRadar_ClampsOutOfRangeTargetsToRadius()
    {
        var proj = SpatialMath.ProjectToRadar(
            Vector3.Zero,
            new Vector3(100f, 0f, 0f),
            new Vector3(0f, 0f, -1f),
            false,
            20f,
            80f);

        Assert.True(proj.IsClamped);
        Assert.InRange(proj.Offset.Length(), 79.99f, 80.01f);
    }

    [Fact]
    public void ComputeOffscreenIndicator_TargetToRight_ClampsToRightEdge()
    {
        var screen = new Vector2(1920f, 1080f);
        var indicator = SpatialMath.ComputeOffscreenIndicator(
            screen,
            cameraPos: Vector3.Zero,
            cameraForward: new Vector3(0f, 0f, -1f),
            cameraRight: new Vector3(1f, 0f, 0f),
            cameraUp: new Vector3(0f, 1f, 0f),
            targetPos: new Vector3(20f, 0f, 5f), // 鏡頭右後方
            edgePadding: 50f);

        Assert.InRange(indicator.Position.X, 1869.9f, 1870.1f);
        Assert.InRange(indicator.Position.Y, 539.9f, 540.1f);
        Assert.InRange(indicator.Direction.X, 0.99f, 1.01f);
        Assert.InRange(MathF.Abs(indicator.AngleRadians), 0f, 0.01f);
    }

    [Fact]
    public void ComputeOffscreenIndicator_TargetDirectlyBehind_FallsBackToBottomEdge()
    {
        var screen = new Vector2(1000f, 800f);
        var indicator = SpatialMath.ComputeOffscreenIndicator(
            screen,
            cameraPos: Vector3.Zero,
            cameraForward: new Vector3(0f, 0f, -1f),
            cameraRight: new Vector3(1f, 0f, 0f),
            cameraUp: new Vector3(0f, 1f, 0f),
            targetPos: new Vector3(0f, 0f, 10f),
            edgePadding: 40f);

        Assert.InRange(indicator.Position.X, 499.9f, 500.1f);
        Assert.InRange(indicator.Position.Y, 759.9f, 760.1f);
    }
}
