using System;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class PlayerEntranceDetectorTests
{
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(2.0);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(1.5);
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private static HousePlayerInfo MakePlayer(uint entityId, string name, bool isLocal = false) => new()
    {
        EntityId = entityId,
        Name = name,
        IsLocalPlayer = isLocal,
    };

    [Fact]
    public void InitialSnapshotAndWarmupPlayers_DoNotTriggerAlert()
    {
        var detector = new PlayerEntranceDetector();

        // 剛進入房屋首次快照（既有玩家 Alice）
        var r1 = detector.Evaluate([MakePlayer(10, "Alice")], localPlayerEntityId: 1, T0, Warmup, Cooldown);
        Assert.Empty(r1.NewlyEnteredPlayers);
        Assert.False(r1.ShouldPlaySound);

        // 暖機期間內（1.2 秒後）陸續載入既有玩家 Bob
        var r2 = detector.Evaluate(
            [MakePlayer(10, "Alice"), MakePlayer(20, "Bob")],
            localPlayerEntityId: 1,
            T0.AddSeconds(1.2),
            Warmup,
            Cooldown);
        Assert.Empty(r2.NewlyEnteredPlayers);
        Assert.False(r2.ShouldPlaySound);
    }

    [Fact]
    public void PlayerEnteringAfterWarmup_TriggersNotificationAndSound()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([MakePlayer(10, "Alice")], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        // 暖機結束後 Charlie 進入房屋
        var result = detector.Evaluate(
            [MakePlayer(10, "Alice"), MakePlayer(30, "Charlie")],
            localPlayerEntityId: 1,
            T0.AddSeconds(2.5),
            Warmup,
            Cooldown);

        Assert.Single(result.NewlyEnteredPlayers);
        Assert.Equal("Charlie", result.NewlyEnteredPlayers[0].Name);
        Assert.True(result.ShouldPlaySound);
    }

    [Fact]
    public void LocalPlayer_NeverTriggersNotification()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        var result = detector.Evaluate(
            [MakePlayer(1, "Myself", isLocal: true), MakePlayer(1, "MyselfById", isLocal: false)],
            localPlayerEntityId: 1,
            T0.AddSeconds(3.0),
            Warmup,
            Cooldown);

        Assert.Empty(result.NewlyEnteredPlayers);
        Assert.False(result.ShouldPlaySound);
    }

    [Fact]
    public void Cooldown_PreventsRepeatedSoundDuringBurstEntry_ThenAllowsAfterElapsed()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        // 同一幀兩人同時進入 -> 只觸發一次播放
        var r1 = detector.Evaluate(
            [MakePlayer(10, "Alice"), MakePlayer(20, "Bob")],
            localPlayerEntityId: 1,
            T0.AddSeconds(2.5),
            Warmup,
            Cooldown);
        Assert.Equal(2, r1.NewlyEnteredPlayers.Count);
        Assert.True(r1.ShouldPlaySound);

        // 冷卻期間內（0.5 秒後）Charlie 進入 -> 仍回報新進玩家，但不重複播音
        var r2 = detector.Evaluate(
            [MakePlayer(10, "Alice"), MakePlayer(20, "Bob"), MakePlayer(30, "Charlie")],
            localPlayerEntityId: 1,
            T0.AddSeconds(3.0),
            Warmup,
            Cooldown);
        Assert.Single(r2.NewlyEnteredPlayers);
        Assert.Equal("Charlie", r2.NewlyEnteredPlayers[0].Name);
        Assert.False(r2.ShouldPlaySound);

        // 冷卻結束後（距離上次播音滿 1.5 秒）Dave 進入 -> 再次播音
        var r3 = detector.Evaluate(
            [MakePlayer(10, "Alice"), MakePlayer(20, "Bob"), MakePlayer(30, "Charlie"), MakePlayer(40, "Dave")],
            localPlayerEntityId: 1,
            T0.AddSeconds(4.0),
            Warmup,
            Cooldown);
        Assert.Single(r3.NewlyEnteredPlayers);
        Assert.Equal("Dave", r3.NewlyEnteredPlayers[0].Name);
        Assert.True(r3.ShouldPlaySound);
    }

    [Fact]
    public void PlayerLeavingAndReentering_TriggersAgain()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([MakePlayer(10, "Alice")], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        // Alice 離開房屋
        var afterLeave = detector.Evaluate([], localPlayerEntityId: 1, T0.AddSeconds(3.0), Warmup, Cooldown);
        Assert.Empty(afterLeave.NewlyEnteredPlayers);
        Assert.False(afterLeave.ShouldPlaySound);

        // Alice 重新進入房屋
        var afterReenter = detector.Evaluate([MakePlayer(10, "Alice")], localPlayerEntityId: 1, T0.AddSeconds(4.0), Warmup, Cooldown);
        Assert.Single(afterReenter.NewlyEnteredPlayers);
        Assert.Equal("Alice", afterReenter.NewlyEnteredPlayers[0].Name);
        Assert.True(afterReenter.ShouldPlaySound);
    }

    [Fact]
    public void Reset_ClearsKnownPlayersAndRestartsWarmup()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([MakePlayer(10, "Alice")], localPlayerEntityId: 1, T0, Warmup, Cooldown);
        detector.Reset();

        // 重新進入房屋後的暖機期間，新出現的玩家不應觸發提示音
        var r1 = detector.Evaluate([MakePlayer(20, "Bob")], localPlayerEntityId: 1, T0.AddSeconds(10.0), Warmup, Cooldown);
        Assert.Empty(r1.NewlyEnteredPlayers);
        Assert.False(r1.ShouldPlaySound);

        var r2 = detector.Evaluate(
            [MakePlayer(20, "Bob"), MakePlayer(30, "Charlie")],
            localPlayerEntityId: 1,
            T0.AddSeconds(11.0),
            Warmup,
            Cooldown);
        Assert.Empty(r2.NewlyEnteredPlayers);
        Assert.False(r2.ShouldPlaySound);

        // 新暖機期過後 Dave 進入則正常觸發
        var r3 = detector.Evaluate(
            [MakePlayer(20, "Bob"), MakePlayer(30, "Charlie"), MakePlayer(40, "Dave")],
            localPlayerEntityId: 1,
            T0.AddSeconds(12.5),
            Warmup,
            Cooldown);
        Assert.Single(r3.NewlyEnteredPlayers);
        Assert.True(r3.ShouldPlaySound);
    }

    [Fact]
    public void NonNetworkedOrBlankNamePlayers_NeverTriggerAlertOrSound()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        var result = detector.Evaluate(
            [
                MakePlayer(PlayerObjectFilter.NonNetworkedEntityId, ""),
                MakePlayer(PlayerObjectFilter.NonNetworkedEntityId, "PreviewClone"),
                MakePlayer(100, ""),
                MakePlayer(101, "   "),
                MakePlayer(0, "ZeroId"),
            ],
            localPlayerEntityId: 1,
            T0.AddSeconds(3.0),
            Warmup,
            Cooldown);

        Assert.Empty(result.NewlyEnteredPlayers);
        Assert.False(result.ShouldPlaySound);
    }

    [Fact]
    public void TransientBlankNamePlayer_TriggersOnceNameIsPopulated()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        // 第 1 幀剛生成尚未填入名稱：不應誤報，也不應先記入已知清單
        var loadingFrame = detector.Evaluate(
            [MakePlayer(50, "")],
            localPlayerEntityId: 1,
            T0.AddSeconds(2.5),
            Warmup,
            Cooldown);
        Assert.Empty(loadingFrame.NewlyEnteredPlayers);
        Assert.False(loadingFrame.ShouldPlaySound);

        // 第 2 幀名稱載入完成：應正確觸發一次帶名稱的進屋通知
        var loadedFrame = detector.Evaluate(
            [MakePlayer(50, "Eve")],
            localPlayerEntityId: 1,
            T0.AddSeconds(2.6),
            Warmup,
            Cooldown);
        Assert.Single(loadedFrame.NewlyEnteredPlayers);
        Assert.Equal("Eve", loadedFrame.NewlyEnteredPlayers[0].Name);
        Assert.True(loadedFrame.ShouldPlaySound);
    }

    [Fact]
    public void DuplicateEntityIdInSameFrame_ReportsOnlyOnce()
    {
        var detector = new PlayerEntranceDetector();

        detector.Evaluate([], localPlayerEntityId: 1, T0, Warmup, Cooldown);

        var result = detector.Evaluate(
            [MakePlayer(60, "Frank"), MakePlayer(60, "Frank")],
            localPlayerEntityId: 1,
            T0.AddSeconds(3.0),
            Warmup,
            Cooldown);

        Assert.Single(result.NewlyEnteredPlayers);
        Assert.Equal("Frank", result.NewlyEnteredPlayers[0].Name);
        Assert.True(result.ShouldPlaySound);
    }
}
