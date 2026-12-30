using System;
using System.Collections.Generic;
using System.Linq;

namespace HousePlayerList.Core;

/// <summary>從遊戲 ContextMenu 讀取的單一選單項目快照。</summary>
public readonly record struct ContextMenuEntrySnapshot(
    int Index,
    string Label,
    byte EventId,
    bool IsDisabled,
    bool IsSubMenu);

/// <summary>選單項目比對狀態。</summary>
public enum ContextMenuMatchStatus
{
    NotFound = 0,
    Found = 1,
    DisabledNoPermission = 2,
}

/// <summary>選單項目比對結果。</summary>
public readonly record struct ContextMenuMatchResult(
    ContextMenuMatchStatus Status,
    int Index,
    string MatchedLabel,
    bool IsSubMenu = false)
{
    public static readonly ContextMenuMatchResult NotFound = new(ContextMenuMatchStatus.NotFound, -1, string.Empty, false);
}

/// <summary>多語系右鍵選單（Bar from Property / 入侵者管理與加入黑名單）及確認視窗比對邏輯。</summary>
public static class ContextMenuMatcher
{
    public static readonly string[] DefaultMainMenuKeywords =
    [
        "入侵者",
        "禁止進入",
        "強制請離",
        "請離房屋",
        "驅離",
        "房屋與庭院",
        "房屋管理",
        "Bar from Property",
        "Estate Holder",
        "立ち入り禁止",
        "ハウスから追い出",
        "退去",
    ];

    public static readonly string[] DefaultSubMenuKeywords =
    [
        "加入禁止進入",
        "登錄禁止進入",
        "登記禁止進入",
        "禁止進入名單",
        "強制請離",
        "驅離",
        "請離",
        "Register as Barred",
        "Barred Character",
        "立ち入り禁止リスト",
        "登録",
    ];

    public static readonly string[] DefaultBlacklistDirectKeywords =
    [
        "加入黑名單",
        "登錄至黑名單",
        "登記至黑名單",
        "登錄黑名單",
        "加入黑名单",
        "Add to Blacklist",
        "ブラックリストに登録",
        "ブラックリストへ登録",
    ];

    public static readonly string[] DefaultBlacklistSubMenuEntryKeywords =
    [
        "屏蔽功能",
        "屏蔽機能",
        "封鎖功能",
        "封鎖機能",
        "黑名單",
        "黑名单",
        "Block Functions",
        "Blacklist",
        "ブラックリスト",
    ];

    public static readonly string[] BlacklistRemoveExcludedKeywords =
    [
        "移除",
        "移出",
        "刪除",
        "删除",
        "解除",
        "Remove",
        "Delete",
        "削除",
    ];

    public static readonly string[] MuteListExcludedKeywords =
    [
        "靜音",
        "静音",
        "Mute",
        "ミュート",
    ];

    public static readonly string[] BlacklistConfirmKeywords =
    [
        "黑名單",
        "黑名单",
        "Blacklist",
        "ブラックリスト",
    ];

    public static IReadOnlyList<string> ParseKeywords(string? customKeywords, IReadOnlyList<string> defaults)
    {
        if (string.IsNullOrWhiteSpace(customKeywords))
            return defaults;

        var parsed = customKeywords
            .Split([',', '，', ';', '；', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(k => k.Trim())
            .Where(k => !string.IsNullOrEmpty(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return parsed.Count > 0 ? parsed : defaults;
    }

    /// <summary>
    /// 在主右鍵選單中尋找「房屋與庭院入侵者管理 / Bar from Property」子選單入口。
    /// 若找到相符文字但處於停用狀態，回傳 DisabledNoPermission。
    /// </summary>
    public static ContextMenuMatchResult FindMainEvictMenu(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        string? customKeywords = null)
    {
        var keywords = ParseKeywords(customKeywords, DefaultMainMenuKeywords);
        return FindMatchingEntry(entries, keywords, subMenuFilter: true);
    }

    /// <summary>
    /// 在子選單中尋找「加入禁止進入名單 / Register as Barred Character」動作項目。
    /// </summary>
    public static ContextMenuMatchResult FindSubEvictMenu(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        string? customKeywords = null)
    {
        var keywords = ParseKeywords(customKeywords, DefaultSubMenuKeywords);
        return FindMatchingEntry(entries, keywords, subMenuFilter: null);
    }

    /// <summary>
    /// 在主右鍵選單中尋找「加入黑名單」直出項目或「屏蔽功能 / Block Functions」子選單入口。
    /// 回傳結果的 IsSubMenu 會標示命中項目是否需要展開子選單。
    /// </summary>
    public static ContextMenuMatchResult FindMainBlacklistMenu(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        string? customKeywords = null)
    {
        if (entries.Count == 0)
            return ContextMenuMatchResult.NotFound;

        if (!string.IsNullOrWhiteSpace(customKeywords))
        {
            var customList = ParseKeywords(customKeywords, DefaultBlacklistDirectKeywords);
            return FindMatchingEntry(
                entries,
                customList,
                subMenuFilter: null,
                alwaysExcludedKeywords: BlacklistRemoveExcludedKeywords,
                leafExcludedKeywords: MuteListExcludedKeywords);
        }

        // 先找主選單直出「加入黑名單」（非子選單），避免不必要展開
        var directMatch = FindMatchingEntry(
            entries,
            DefaultBlacklistDirectKeywords,
            subMenuFilter: false,
            alwaysExcludedKeywords: BlacklistRemoveExcludedKeywords,
            leafExcludedKeywords: MuteListExcludedKeywords);

        if (directMatch.Status == ContextMenuMatchStatus.Found)
            return directMatch;

        // 再找 7.0+「屏蔽功能 / Block Functions / 黑名單」子選單入口
        var subEntryMatch = FindMatchingEntry(
            entries,
            DefaultBlacklistSubMenuEntryKeywords,
            subMenuFilter: true,
            alwaysExcludedKeywords: BlacklistRemoveExcludedKeywords);

        if (subEntryMatch.Status != ContextMenuMatchStatus.NotFound)
            return subEntryMatch;

        return directMatch;
    }

    /// <summary>
    /// 在子選單中尋找「加入黑名單 / Add to Blacklist」動作項目，嚴格排除移除黑名單與靜音名單項目。
    /// </summary>
    public static ContextMenuMatchResult FindSubBlacklistMenu(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        string? customKeywords = null)
    {
        var keywords = ParseKeywords(customKeywords, DefaultBlacklistDirectKeywords);
        return FindMatchingEntry(
            entries,
            keywords,
            subMenuFilter: false,
            alwaysExcludedKeywords: BlacklistRemoveExcludedKeywords,
            leafExcludedKeywords: MuteListExcludedKeywords);
    }

    /// <summary>
    /// 確認 SelectYesno 對話框內容確實指向目標玩家，防止誤點其他系統確認視窗。
    /// </summary>
    public static bool ValidateYesNoPrompt(string? promptText, string? targetPlayerName)
    {
        if (string.IsNullOrWhiteSpace(promptText) || string.IsNullOrWhiteSpace(targetPlayerName))
            return false;

        return promptText.Contains(targetPlayerName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 確認加入遊戲黑名單的 SelectYesno 對話框內容（支援含角色名或含黑名單字樣，並嚴格排除移除／刪除確認視窗）。
    /// </summary>
    public static bool ValidateBlacklistYesNoPrompt(string? promptText, string? targetPlayerName)
    {
        if (string.IsNullOrWhiteSpace(promptText))
            return false;

        if (ContainsAnyKeyword(promptText, BlacklistRemoveExcludedKeywords))
            return false;

        if (!string.IsNullOrWhiteSpace(targetPlayerName)
            && promptText.Contains(targetPlayerName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ContainsAnyKeyword(promptText, BlacklistConfirmKeywords);
    }

    private static ContextMenuMatchResult FindMatchingEntry(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        IReadOnlyList<string> keywords,
        bool? subMenuFilter,
        IReadOnlyList<string>? alwaysExcludedKeywords = null,
        IReadOnlyList<string>? leafExcludedKeywords = null)
    {
        if (entries.Count == 0 || keywords.Count == 0)
            return ContextMenuMatchResult.NotFound;

        ContextMenuEntrySnapshot? disabledFallback = null;

        foreach (var keyword in keywords)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Label))
                    continue;

                if (subMenuFilter.HasValue && entry.IsSubMenu != subMenuFilter.Value)
                    continue;

                if (alwaysExcludedKeywords != null && ContainsAnyKeyword(entry.Label, alwaysExcludedKeywords))
                    continue;

                if (!entry.IsSubMenu && leafExcludedKeywords != null && ContainsAnyKeyword(entry.Label, leafExcludedKeywords))
                    continue;

                if (!entry.Label.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!entry.IsDisabled)
                {
                    return new ContextMenuMatchResult(
                        ContextMenuMatchStatus.Found,
                        entry.Index,
                        entry.Label,
                        entry.IsSubMenu);
                }

                disabledFallback ??= entry;
            }
        }

        if (disabledFallback.HasValue)
        {
            return new ContextMenuMatchResult(
                ContextMenuMatchStatus.DisabledNoPermission,
                disabledFallback.Value.Index,
                disabledFallback.Value.Label,
                disabledFallback.Value.IsSubMenu);
        }

        return ContextMenuMatchResult.NotFound;
    }

    private static bool ContainsAnyKeyword(string text, IReadOnlyList<string> keywords)
    {
        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
