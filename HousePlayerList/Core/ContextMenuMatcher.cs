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
    string MatchedLabel)
{
    public static readonly ContextMenuMatchResult NotFound = new(ContextMenuMatchStatus.NotFound, -1, string.Empty);
}

/// <summary>多語系右鍵選單（Bar from Property / 入侵者管理）與確認視窗比對邏輯。</summary>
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
        return FindMatchingEntry(entries, keywords, requireSubMenu: true);
    }

    /// <summary>
    /// 在子選單中尋找「加入禁止進入名單 / Register as Barred Character」動作項目。
    /// </summary>
    public static ContextMenuMatchResult FindSubEvictMenu(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        string? customKeywords = null)
    {
        var keywords = ParseKeywords(customKeywords, DefaultSubMenuKeywords);
        return FindMatchingEntry(entries, keywords, requireSubMenu: false);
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

    private static ContextMenuMatchResult FindMatchingEntry(
        IReadOnlyList<ContextMenuEntrySnapshot> entries,
        IReadOnlyList<string> keywords,
        bool requireSubMenu)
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

                if (requireSubMenu && !entry.IsSubMenu)
                    continue;

                if (!entry.Label.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!entry.IsDisabled)
                {
                    return new ContextMenuMatchResult(ContextMenuMatchStatus.Found, entry.Index, entry.Label);
                }

                disabledFallback ??= entry;
            }
        }

        if (disabledFallback.HasValue)
        {
            return new ContextMenuMatchResult(
                ContextMenuMatchStatus.DisabledNoPermission,
                disabledFallback.Value.Index,
                disabledFallback.Value.Label);
        }

        return ContextMenuMatchResult.NotFound;
    }
}
