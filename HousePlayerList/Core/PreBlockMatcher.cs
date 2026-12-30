using System;
using System.Collections.Generic;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>自動驅離前置條件評估結果。</summary>
public enum AutoEvictionGateResult
{
    Allowed = 0,
    Disabled = 1,
    ZoneNotAllowed = 2,
    NotAfk = 3,
}

/// <summary>解析後的預先封鎖目標（名稱與選填伺服器）。</summary>
public readonly record struct ParsedBlockTarget(string Name, string HomeWorld)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(this.Name);
    public string DisplayTarget => string.IsNullOrWhiteSpace(this.HomeWorld)
        ? this.Name
        : $"{this.Name}@{this.HomeWorld}";
}

/// <summary>預先封鎖名單正規化、比對與自動驅離前置條件評估純邏輯。</summary>
public static class PreBlockMatcher
{
    /// <summary>FFXIV OnlineStatus Excel 表中「離開（Away from Keyboard / AFK）」的 RowId。</summary>
    public const uint OnlineStatusAfkId = 17;

    /// <summary>解析「角色名稱」或「角色名稱@伺服器」（支援全形 ＠ 與多餘空白）。</summary>
    public static ParsedBlockTarget ParseTarget(string? rawTarget)
    {
        if (string.IsNullOrWhiteSpace(rawTarget))
            return new ParsedBlockTarget(string.Empty, string.Empty);

        var cleaned = rawTarget.Trim();
        var atIdx = cleaned.IndexOfAny(['@', '＠']);
        if (atIdx < 0)
        {
            return new ParsedBlockTarget(NormalizeWhitespace(cleaned), string.Empty);
        }

        var name = NormalizeWhitespace(cleaned[..atIdx]);
        var world = NormalizeWhitespace(cleaned[(atIdx + 1)..]);
        return new ParsedBlockTarget(name, world);
    }

    /// <summary>解析 `/hpl block add 名稱[@伺服器] [| 備註]` 參數。</summary>
    public static (ParsedBlockTarget Target, string Note) ParseAddCommandArgs(string? rawArgs)
    {
        if (string.IsNullOrWhiteSpace(rawArgs))
            return (default, string.Empty);

        var trimmed = rawArgs.Trim();
        var sepIdx = trimmed.IndexOfAny(['|', '｜']);
        if (sepIdx < 0)
        {
            return (ParseTarget(trimmed), string.Empty);
        }

        var targetPart = trimmed[..sepIdx];
        var notePart = trimmed[(sepIdx + 1)..].Trim();
        return (ParseTarget(targetPart), notePart);
    }

    /// <summary>判斷兩筆預先封鎖目標是否代表同一個鍵值（名稱與伺服器皆不區分大小寫）。</summary>
    public static bool AreSameKey(string nameA, string worldA, string nameB, string worldB)
    {
        return string.Equals(NormalizeWhitespace(nameA), NormalizeWhitespace(nameB), StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeWhitespace(worldA), NormalizeWhitespace(worldB), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>對單一玩家比對自訂預先封鎖名單與遊戲內建黑名單。</summary>
    public static BlockMatchInfo Match(
        string? playerName,
        string? homeWorld,
        IReadOnlyList<PreBlockEntry>? entries,
        BlockMatchSource gameBlacklistSource)
    {
        var normalizedName = NormalizeWhitespace(playerName);
        var normalizedWorld = NormalizeWhitespace(homeWorld);

        PreBlockEntry? exactMatch = null;
        PreBlockEntry? wildcardWorldMatch = null;

        if (!string.IsNullOrEmpty(normalizedName) && entries != null)
        {
            foreach (var entry in entries)
            {
                if (entry == null || !entry.Enabled)
                    continue;

                var entryName = NormalizeWhitespace(entry.Name);
                if (string.IsNullOrEmpty(entryName))
                    continue;

                if (!string.Equals(entryName, normalizedName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var entryWorld = NormalizeWhitespace(entry.HomeWorld);
                if (string.IsNullOrEmpty(entryWorld))
                {
                    wildcardWorldMatch ??= entry;
                }
                else if (!string.IsNullOrEmpty(normalizedWorld)
                    && string.Equals(entryWorld, normalizedWorld, StringComparison.OrdinalIgnoreCase))
                {
                    exactMatch = entry;
                    break;
                }
            }
        }

        var matchedEntry = exactMatch ?? wildcardWorldMatch;
        var source = gameBlacklistSource;
        if (matchedEntry != null)
        {
            source |= BlockMatchSource.CustomPreBlock;
        }

        return source == BlockMatchSource.None
            ? BlockMatchInfo.None
            : new BlockMatchInfo(source, matchedEntry);
    }

    /// <summary>評估目前是否符合自動驅離的前置條件（總開關、區域限制、離開 AFK 條件）。</summary>
    public static AutoEvictionGateResult EvaluateAutoEvictionGate(
        bool enableAutoEviction,
        HousingZoneKind zoneKind,
        bool allowOutdoorHousing,
        bool onlyWhenAfk,
        uint localPlayerOnlineStatusId)
    {
        if (!enableAutoEviction)
            return AutoEvictionGateResult.Disabled;

        var zoneAllowed = zoneKind switch
        {
            HousingZoneKind.Indoor => true,
            HousingZoneKind.Outdoor => allowOutdoorHousing,
            _ => false,
        };

        if (!zoneAllowed)
            return AutoEvictionGateResult.ZoneNotAllowed;

        if (onlyWhenAfk && localPlayerOnlineStatusId != OnlineStatusAfkId)
            return AutoEvictionGateResult.NotAfk;

        return AutoEvictionGateResult.Allowed;
    }

    /// <summary>評估目前是否符合自動將預先封鎖名單玩家加入遊戲黑名單的前置條件（總開關、區域限制、離開 AFK 條件）。</summary>
    public static AutoEvictionGateResult EvaluateAutoBlacklistGate(
        bool enableAutoBlacklist,
        HousingZoneKind zoneKind,
        bool allowOutdoorHousing,
        bool onlyWhenAfk,
        uint localPlayerOnlineStatusId)
    {
        if (!enableAutoBlacklist)
            return AutoEvictionGateResult.Disabled;

        var zoneAllowed = zoneKind switch
        {
            HousingZoneKind.Indoor => true,
            HousingZoneKind.Workshop => true,
            HousingZoneKind.Outdoor => allowOutdoorHousing,
            _ => false,
        };

        if (!zoneAllowed)
            return AutoEvictionGateResult.ZoneNotAllowed;

        if (onlyWhenAfk && localPlayerOnlineStatusId != OnlineStatusAfkId)
            return AutoEvictionGateResult.NotAfk;

        return AutoEvictionGateResult.Allowed;
    }

    /// <summary>建立單一玩家於本場停留期間使用的穩定追蹤鍵值。</summary>
    public static string BuildPlayerTrackKey(ulong contentId, string? name, string? homeWorld)
    {
        if (contentId != 0)
            return $"cid:{contentId}";

        var n = NormalizeWhitespace(name).ToLowerInvariant();
        var w = NormalizeWhitespace(homeWorld).ToLowerInvariant();
        return string.IsNullOrEmpty(w) ? $"name:{n}" : $"name:{n}@{w}";
    }

    private static string NormalizeWhitespace(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var span = value.Trim();
        Span<char> buffer = span.Length <= 256 ? stackalloc char[span.Length] : new char[span.Length];
        var writeIdx = 0;
        var prevSpace = false;

        foreach (var ch in span)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    buffer[writeIdx++] = ' ';
                    prevSpace = true;
                }
            }
            else
            {
                buffer[writeIdx++] = ch;
                prevSpace = false;
            }
        }

        return new string(buffer[..writeIdx]);
    }
}
