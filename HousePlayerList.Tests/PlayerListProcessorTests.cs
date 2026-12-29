using System.Collections.Generic;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class PlayerListProcessorTests
{
    private static List<HousePlayerInfo> SamplePlayers() =>
    [
        new() { EntityId = 1, Name = "Charlie", HomeWorld = "Bahamut", JobAbbreviation = "WHM", JobName = "白魔法師", Distance = 12.0f, HeightDelta = 4.0f, IsMarked = false },
        new() { EntityId = 2, Name = "Alice", HomeWorld = "Ifrit", JobAbbreviation = "BRD", JobName = "吟遊詩人", Distance = 5.0f, HeightDelta = 0.0f, IsMarked = false },
        new() { EntityId = 3, Name = "Bob", HomeWorld = "Bahamut", JobAbbreviation = "PLD", JobName = "騎士", Distance = 20.0f, HeightDelta = -3.5f, IsMarked = true },
    ];

    [Fact]
    public void FilterAndSort_PinsMarkedFirst_ThenSortsByDistance()
    {
        var result = PlayerListProcessor.FilterAndSort(SamplePlayers(), string.Empty, PlayerSortMode.DistanceAsc, pinnedMarkedFirst: true);

        Assert.Equal(3, result.Count);
        Assert.Equal("Bob", result[0].Name);
        Assert.Equal("Alice", result[1].Name);
        Assert.Equal("Charlie", result[2].Name);
    }

    [Fact]
    public void FilterAndSort_WithoutPin_SortsByHeightDesc()
    {
        var result = PlayerListProcessor.FilterAndSort(SamplePlayers(), null, PlayerSortMode.HeightDesc, pinnedMarkedFirst: false);

        Assert.Equal("Charlie", result[0].Name);
        Assert.Equal("Alice", result[1].Name);
        Assert.Equal("Bob", result[2].Name);
    }

    [Fact]
    public void FilterAndSort_MatchesNameWorldAndChineseJobName()
    {
        var byChineseJob = PlayerListProcessor.FilterAndSort(SamplePlayers(), "白魔法", PlayerSortMode.DistanceAsc, false);
        Assert.Single(byChineseJob);
        Assert.Equal("Charlie", byChineseJob[0].Name);

        var byWorld = PlayerListProcessor.FilterAndSort(SamplePlayers(), "ifrit", PlayerSortMode.DistanceAsc, false);
        Assert.Single(byWorld);
        Assert.Equal("Alice", byWorld[0].Name);
    }

    [Fact]
    public void FilterAndSort_CanFilterOnlyBlocked_PinBlockedFirst_AndSearchBlockNote()
    {
        var players = new List<HousePlayerInfo>
        {
            new() { EntityId = 1, Name = "Normal", Distance = 2.0f, IsMarked = true },
            new()
            {
                EntityId = 2,
                Name = "Intruder",
                Distance = 15.0f,
                BlockMatch = new BlockMatchInfo(
                    BlockMatchSource.CustomPreBlock,
                    new PreBlockEntry { Name = "Intruder", Note = "惡意刷頻" }),
            },
        };

        var pinned = PlayerListProcessor.FilterAndSort(
            players,
            string.Empty,
            PlayerSortMode.DistanceAsc,
            pinnedMarkedFirst: true,
            onlyBlocked: false,
            pinBlockedFirst: true);
        Assert.Equal("Intruder", pinned[0].Name);

        var onlyBlocked = PlayerListProcessor.FilterAndSort(
            players,
            string.Empty,
            PlayerSortMode.DistanceAsc,
            pinnedMarkedFirst: false,
            onlyBlocked: true,
            pinBlockedFirst: false);
        Assert.Single(onlyBlocked);
        Assert.Equal("Intruder", onlyBlocked[0].Name);

        var byNote = PlayerListProcessor.FilterAndSort(
            players,
            "刷頻",
            PlayerSortMode.DistanceAsc,
            pinnedMarkedFirst: false);
        Assert.Single(byNote);
        Assert.Equal("Intruder", byNote[0].Name);
    }
}
