using System.Collections.Generic;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class PreBlockMatcherTests
{
    [Fact]
    public void ParseTarget_NormalizesWhitespaceAndFullwidthAt()
    {
        var parsed = PreBlockMatcher.ParseTarget("  Bad   Player ＠  Bahamut  ");
        Assert.True(parsed.IsValid);
        Assert.Equal("Bad Player", parsed.Name);
        Assert.Equal("Bahamut", parsed.HomeWorld);
        Assert.Equal("Bad Player@Bahamut", parsed.DisplayTarget);

        var nameOnly = PreBlockMatcher.ParseTarget("Solo Troll");
        Assert.Equal("Solo Troll", nameOnly.Name);
        Assert.Equal(string.Empty, nameOnly.HomeWorld);
    }

    [Fact]
    public void ParseAddCommandArgs_SupportsHalfAndFullwidthPipeNote()
    {
        var (t1, n1) = PreBlockMatcher.ParseAddCommandArgs("Alice Smith@Ifrit | 惡意騷擾");
        Assert.Equal("Alice Smith", t1.Name);
        Assert.Equal("Ifrit", t1.HomeWorld);
        Assert.Equal("惡意騷擾", n1);

        var (t2, n2) = PreBlockMatcher.ParseAddCommandArgs("Bob｜常亂入");
        Assert.Equal("Bob", t2.Name);
        Assert.Equal(string.Empty, t2.HomeWorld);
        Assert.Equal("常亂入", n2);
    }

    [Fact]
    public void Match_PrefersExactWorldOverWildcard_AndIgnoresDisabled()
    {
        var entries = new List<PreBlockEntry>
        {
            new() { Name = "Alice", HomeWorld = "", Note = "全服通用", Enabled = true },
            new() { Name = "Alice", HomeWorld = "Bahamut", Note = "巴哈精準", Enabled = true },
            new() { Name = "Charlie", HomeWorld = "", Note = "已停用", Enabled = false },
        };

        var exact = PreBlockMatcher.Match("alice", "bahamut", entries, BlockMatchSource.None);
        Assert.True(exact.IsBlocked);
        Assert.True(exact.IsCustomPreBlocked);
        Assert.Equal("巴哈精準", exact.Note);

        var wildcard = PreBlockMatcher.Match("Alice", "Ifrit", entries, BlockMatchSource.None);
        Assert.True(wildcard.IsBlocked);
        Assert.Equal("全服通用", wildcard.Note);

        var disabled = PreBlockMatcher.Match("Charlie", "Bahamut", entries, BlockMatchSource.None);
        Assert.False(disabled.IsBlocked);
    }

    [Fact]
    public void Match_MergesGameBlacklistSource()
    {
        var entries = new List<PreBlockEntry>
        {
            new() { Name = "Alice", HomeWorld = "Ifrit", Note = "曾鬧場", Enabled = true },
        };

        var both = PreBlockMatcher.Match("Alice", "Ifrit", entries, BlockMatchSource.GameBlacklistByAccount);
        Assert.True(both.IsBlocked);
        Assert.True(both.IsCustomPreBlocked);
        Assert.True(both.IsGameBlacklisted);
        Assert.Equal("預先封鎖 + 遊戲黑名單", both.SourceSummary);

        var gameOnly = PreBlockMatcher.Match("Unknown Alt", "Ifrit", entries, BlockMatchSource.GameBlacklistByAccount);
        Assert.True(gameOnly.IsBlocked);
        Assert.False(gameOnly.IsCustomPreBlocked);
        Assert.True(gameOnly.IsGameBlacklisted);
        Assert.Equal("遊戲黑名單（同帳號）", gameOnly.SourceSummary);
    }

    [Fact]
    public void EvaluateAutoEvictionGate_EnforcesMasterToggleZoneAndAfkRequirement()
    {
        // 總開關關閉
        Assert.Equal(
            AutoEvictionGateResult.Disabled,
            PreBlockMatcher.EvaluateAutoEvictionGate(false, HousingZoneKind.Indoor, false, false, PreBlockMatcher.OnlineStatusAfkId));

        // 室內正常允許
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.Indoor, false, false, 0));

        // 全地圖測試模式絕對禁止自動驅離
        Assert.Equal(
            AutoEvictionGateResult.ZoneNotAllowed,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.DebugAnywhere, true, false, PreBlockMatcher.OnlineStatusAfkId));

        // 戶外依設定控制
        Assert.Equal(
            AutoEvictionGateResult.ZoneNotAllowed,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.Outdoor, allowOutdoorHousing: false, false, 0));
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.Outdoor, allowOutdoorHousing: true, false, 0));

        // 僅在離開（AFK）狀態執行
        Assert.Equal(
            AutoEvictionGateResult.NotAfk,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.Indoor, false, onlyWhenAfk: true, localPlayerOnlineStatusId: 0));
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoEvictionGate(true, HousingZoneKind.Indoor, false, onlyWhenAfk: true, localPlayerOnlineStatusId: PreBlockMatcher.OnlineStatusAfkId));
    }

    [Fact]
    public void EvaluateAutoBlacklistGate_EnforcesMasterToggleZoneAndAfkRequirement()
    {
        // 總開關關閉
        Assert.Equal(
            AutoEvictionGateResult.Disabled,
            PreBlockMatcher.EvaluateAutoBlacklistGate(false, HousingZoneKind.Indoor, false, false, PreBlockMatcher.OnlineStatusAfkId));

        // 室內與地下工房正常允許
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Indoor, false, false, 0));
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Workshop, false, false, 0));

        // 全地圖測試模式絕對禁止自動加入遊戲黑名單
        Assert.Equal(
            AutoEvictionGateResult.ZoneNotAllowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.DebugAnywhere, true, false, PreBlockMatcher.OnlineStatusAfkId));

        // 戶外依設定控制
        Assert.Equal(
            AutoEvictionGateResult.ZoneNotAllowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Outdoor, allowOutdoorHousing: false, false, 0));
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Outdoor, allowOutdoorHousing: true, false, 0));

        // 僅在離開（AFK）狀態執行
        Assert.Equal(
            AutoEvictionGateResult.NotAfk,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Indoor, false, onlyWhenAfk: true, localPlayerOnlineStatusId: 0));
        Assert.Equal(
            AutoEvictionGateResult.Allowed,
            PreBlockMatcher.EvaluateAutoBlacklistGate(true, HousingZoneKind.Indoor, false, onlyWhenAfk: true, localPlayerOnlineStatusId: PreBlockMatcher.OnlineStatusAfkId));
    }
}
