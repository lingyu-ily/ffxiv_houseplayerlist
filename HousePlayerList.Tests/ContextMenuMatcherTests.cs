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
}
