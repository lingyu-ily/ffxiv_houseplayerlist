using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class PlayerObjectFilterTests
{
    [Theory]
    [InlineData(0u, false)]
    [InlineData(PlayerObjectFilter.NonNetworkedEntityId, false)]
    [InlineData(0x1000_0001u, true)]
    [InlineData(12345u, true)]
    public void IsValidNetworkedEntityId_FiltersZeroAndNonNetworkedSentinel(uint entityId, bool expected)
    {
        Assert.Equal(expected, PlayerObjectFilter.IsValidNetworkedEntityId(entityId));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(199, true)]
    [InlineData(200, false)]
    [InlineData(240, false)]
    [InlineData(448, false)]
    public void IsNetworkedCharacterSlot_OnlyAcceptsCharacterManagerRange(int objectIndex, bool expected)
    {
        Assert.Equal(expected, PlayerObjectFilter.IsNetworkedCharacterSlot(objectIndex));
    }

    [Theory]
    [InlineData(2, 0x1000_1234u, "Alice", true)]
    [InlineData(198, 0x1000_5678u, "林小明", true)]
    [InlineData(200, 0x1000_1234u, "Alice", false)] // ClientObjects 預覽角色槽位
    [InlineData(240, PlayerObjectFilter.NonNetworkedEntityId, "", false)] // 角色視窗／試穿／肖像預覽角色
    [InlineData(2, PlayerObjectFilter.NonNetworkedEntityId, "Alice", false)] // 非連線哨兵 EntityId
    [InlineData(2, 0u, "Alice", false)] // EntityId 為 0
    [InlineData(2, 0x1000_1234u, "", false)] // 空名稱
    [InlineData(2, 0x1000_1234u, "   ", false)] // 純空白名稱
    [InlineData(2, 0x1000_1234u, "\0", false)] // 控制／空字元名稱
    [InlineData(2, 0x1000_1234u, null, false)] // null 名稱
    public void IsTrackablePlayer_ValidatesSlotEntityIdAndName(
        int objectIndex,
        uint entityId,
        string? name,
        bool expected)
    {
        Assert.Equal(expected, PlayerObjectFilter.IsTrackablePlayer(objectIndex, entityId, name));
    }

    [Fact]
    public void FormatEnteredPlayerNames_SkipsBlankNamesAndJoinsValidNames()
    {
        HousePlayerInfo[] players =
        [
            new() { EntityId = 10, Name = "" },
            new() { EntityId = 20, Name = "  Alice  " },
            new() { EntityId = 30, Name = "   " },
            new() { EntityId = 40, Name = "Bob" },
        ];

        Assert.Equal("Alice、Bob", PlayerObjectFilter.FormatEnteredPlayerNames(players));
    }

    [Fact]
    public void FormatEnteredPlayerNames_ReturnsEmptyWhenAllNamesBlank()
    {
        HousePlayerInfo[] players =
        [
            new() { EntityId = 10, Name = "" },
            new() { EntityId = 20, Name = "   " },
        ];

        Assert.Equal(string.Empty, PlayerObjectFilter.FormatEnteredPlayerNames(players));
    }
}
