using HousePlayerList.Core;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class ContextMenuMatcherTests
{
    [Fact]
    public void FindMainEvictMenu_MatchesSubMenuAcrossLanguages()
    {
        ContextMenuEntrySnapshot[] entries =
        [
            new(0, "查看裝備", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "房屋與庭院入侵者管理", 42, IsDisabled: false, IsSubMenu: true),
            new(2, "加入黑名單", 50, IsDisabled: false, IsSubMenu: false),
        ];

        var tcResult = ContextMenuMatcher.FindMainEvictMenu(entries);
        Assert.Equal(ContextMenuMatchStatus.Found, tcResult.Status);
        Assert.Equal(1, tcResult.Index);

        ContextMenuEntrySnapshot[] enEntries =
        [
            new(0, "Examine", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "Bar from Property", 42, IsDisabled: false, IsSubMenu: true),
        ];

        var enResult = ContextMenuMatcher.FindMainEvictMenu(enEntries);
        Assert.Equal(ContextMenuMatchStatus.Found, enResult.Status);
        Assert.Equal(1, enResult.Index);
    }

    [Fact]
    public void FindMainEvictMenu_IgnoresNonSubMenuAndDetectsDisabledNoPermission()
    {
        ContextMenuEntrySnapshot[] entries =
        [
            new(0, "驅離（一般按鈕非子選單）", 10, IsDisabled: false, IsSubMenu: false),
            new(1, "房屋與庭院入侵者管理", 42, IsDisabled: true, IsSubMenu: true),
        ];

        var result = ContextMenuMatcher.FindMainEvictMenu(entries);
        Assert.Equal(ContextMenuMatchStatus.DisabledNoPermission, result.Status);
        Assert.Equal(1, result.Index);
    }

    [Fact]
    public void FindSubEvictMenu_SupportsCustomKeywordsOverride()
    {
        ContextMenuEntrySnapshot[] entries =
        [
            new(0, "查看設定", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "繁中特殊驅離譯名", 2, IsDisabled: false, IsSubMenu: false),
        ];

        var defaultResult = ContextMenuMatcher.FindSubEvictMenu(entries);
        Assert.Equal(ContextMenuMatchStatus.Found, defaultResult.Status);

        var customResult = ContextMenuMatcher.FindSubEvictMenu(entries, "自訂不存在字詞, 繁中特殊驅離譯名");
        Assert.Equal(ContextMenuMatchStatus.Found, customResult.Status);
        Assert.Equal(1, customResult.Index);
    }

    [Fact]
    public void ValidateYesNoPrompt_RequiresTargetPlayerName()
    {
        Assert.True(ContextMenuMatcher.ValidateYesNoPrompt("要將 Bad Player 加入禁止進入名單嗎？", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateYesNoPrompt("要將 Other Person 加入禁止進入名單嗎？", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateYesNoPrompt("確定要登出遊戲嗎？", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateYesNoPrompt("", "Bad Player"));
    }

    [Fact]
    public void FindMainBlacklistMenu_MatchesDirectItemAndSubMenuAcrossLanguages()
    {
        ContextMenuEntrySnapshot[] directEntries =
        [
            new(0, "查看裝備", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "加入黑名單", 50, IsDisabled: false, IsSubMenu: false),
        ];

        var directResult = ContextMenuMatcher.FindMainBlacklistMenu(directEntries);
        Assert.Equal(ContextMenuMatchStatus.Found, directResult.Status);
        Assert.Equal(1, directResult.Index);
        Assert.False(directResult.IsSubMenu);

        ContextMenuEntrySnapshot[] subMenuEntries =
        [
            new(0, "Examine", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "Block Functions", 45, IsDisabled: false, IsSubMenu: true),
        ];

        var subResult = ContextMenuMatcher.FindMainBlacklistMenu(subMenuEntries);
        Assert.Equal(ContextMenuMatchStatus.Found, subResult.Status);
        Assert.Equal(1, subResult.Index);
        Assert.True(subResult.IsSubMenu);

        ContextMenuEntrySnapshot[] combinedSubEntries =
        [
            new(0, "查看裝備", 1, IsDisabled: false, IsSubMenu: false),
            new(1, "黑名單與靜音", 46, IsDisabled: false, IsSubMenu: true),
        ];

        var combinedResult = ContextMenuMatcher.FindMainBlacklistMenu(combinedSubEntries);
        Assert.Equal(ContextMenuMatchStatus.Found, combinedResult.Status);
        Assert.Equal(1, combinedResult.Index);
        Assert.True(combinedResult.IsSubMenu);
    }

    [Fact]
    public void FindMainAndSubBlacklistMenu_ExcludesRemoveAndMuteItems()
    {
        ContextMenuEntrySnapshot[] mainDangerous =
        [
            new(0, "移出黑名單", 50, IsDisabled: false, IsSubMenu: false),
            new(1, "Remove from Blacklist", 51, IsDisabled: false, IsSubMenu: false),
            new(2, "加入靜音名單", 52, IsDisabled: false, IsSubMenu: false),
            new(3, "ブラックリストから削除", 53, IsDisabled: false, IsSubMenu: false),
        ];

        Assert.Equal(ContextMenuMatchStatus.NotFound, ContextMenuMatcher.FindMainBlacklistMenu(mainDangerous).Status);
        Assert.Equal(ContextMenuMatchStatus.NotFound, ContextMenuMatcher.FindSubBlacklistMenu(mainDangerous).Status);

        ContextMenuEntrySnapshot[] subEntries =
        [
            new(0, "加入靜音名單", 60, IsDisabled: false, IsSubMenu: false),
            new(1, "移出黑名單", 61, IsDisabled: false, IsSubMenu: false),
            new(2, "加入黑名單", 62, IsDisabled: false, IsSubMenu: false),
        ];

        var subMatch = ContextMenuMatcher.FindSubBlacklistMenu(subEntries);
        Assert.Equal(ContextMenuMatchStatus.Found, subMatch.Status);
        Assert.Equal(2, subMatch.Index);
        Assert.False(subMatch.IsSubMenu);
    }

    [Fact]
    public void FindMainBlacklistMenu_DetectsDisabledAndSupportsCustomOverride()
    {
        ContextMenuEntrySnapshot[] disabledEntries =
        [
            new(0, "加入黑名單", 50, IsDisabled: true, IsSubMenu: false),
        ];

        var disabled = ContextMenuMatcher.FindMainBlacklistMenu(disabledEntries);
        Assert.Equal(ContextMenuMatchStatus.DisabledNoPermission, disabled.Status);
        Assert.Equal(0, disabled.Index);

        ContextMenuEntrySnapshot[] customEntries =
        [
            new(0, "繁中特殊黑名單子選單", 55, IsDisabled: false, IsSubMenu: true),
        ];

        var custom = ContextMenuMatcher.FindMainBlacklistMenu(customEntries, "繁中特殊黑名單子選單");
        Assert.Equal(ContextMenuMatchStatus.Found, custom.Status);
        Assert.Equal(0, custom.Index);
        Assert.True(custom.IsSubMenu);
    }

    [Fact]
    public void ValidateBlacklistYesNoPrompt_AcceptsNameOrBlacklistKeywordAndRejectsRemoval()
    {
        Assert.True(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("要將 Bad Player 加入黑名單嗎？", "Bad Player"));
        Assert.True(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("確定要將該角色加入黑名單嗎？", "Bad Player"));
        Assert.True(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("Are you sure you wish to add this character to your blacklist?", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("要將 Bad Player 從黑名單移除嗎？", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("Remove Bad Player from your blacklist?", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("確定要登出遊戲嗎？", "Bad Player"));
        Assert.False(ContextMenuMatcher.ValidateBlacklistYesNoPrompt("", "Bad Player"));
    }
}
