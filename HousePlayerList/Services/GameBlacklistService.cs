using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using HousePlayerList.Models;

namespace HousePlayerList.Services;

/// <summary>FFXIV 遊戲內建黑名單快照。</summary>
public readonly record struct GameBlacklistSnapshot(
    bool IsAvailable,
    int Count,
    int MaxCount,
    IReadOnlyList<string> CharacterNames)
{
    public bool IsFull => this.IsAvailable && this.MaxCount > 0 && this.Count >= this.MaxCount;
}

/// <summary>透過 FFXIVClientStructs 讀取 FFXIV 7.30 遊戲內建黑名單（InfoProxyBlacklist）。</summary>
public sealed class GameBlacklistService
{
    private readonly IPluginLog log;

    public GameBlacklistService(IPluginLog log)
    {
        this.log = log;
    }

    /// <summary>依角色的 AccountId 與 ContentId 查詢是否命中遊戲內建黑名單。</summary>
    public unsafe BlockMatchSource CheckPlayer(ulong accountId, ulong contentId)
    {
        if (accountId == 0 && contentId == 0)
            return BlockMatchSource.None;

        try
        {
            var proxy = InfoProxyBlacklist.Instance();
            if (proxy == null)
                return BlockMatchSource.None;

            var result = proxy->GetBlockResultType(accountId, contentId);
            return result switch
            {
                InfoProxyBlacklist.BlockResultType.BlockedByAccountId => BlockMatchSource.GameBlacklistByAccount,
                InfoProxyBlacklist.BlockResultType.BlockedByContentId => BlockMatchSource.GameBlacklistByContentId,
                _ => BlockMatchSource.None,
            };
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "查詢遊戲內建黑名單失敗");
            return BlockMatchSource.None;
        }
    }

    /// <summary>檢查遊戲內建黑名單是否已達容量上限（通常為 200 筆）。</summary>
    public unsafe bool IsBlacklistFull(out int count, out int maxCount)
    {
        count = 0;
        maxCount = 0;

        try
        {
            var proxy = InfoProxyBlacklist.Instance();
            if (proxy == null)
                return false;

            maxCount = proxy->BlockedCharacters.Length;
            count = Math.Clamp(proxy->BlockedCharactersCount, 0, maxCount);
            return maxCount > 0 && count >= maxCount;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "檢查遊戲內建黑名單容量上限失敗");
            return false;
        }
    }

    /// <summary>取得目前遊戲內建黑名單的筆數、上限與角色名稱清單（供設定頁預覽）。</summary>
    public unsafe GameBlacklistSnapshot GetSnapshot()
    {
        try
        {
            var proxy = InfoProxyBlacklist.Instance();
            if (proxy == null)
                return new GameBlacklistSnapshot(false, 0, 0, []);

            var span = proxy->BlockedCharacters;
            var maxCount = span.Length;
            var count = Math.Clamp(proxy->BlockedCharactersCount, 0, maxCount);
            var names = new List<string>(count);

            for (var i = 0; i < count; i++)
            {
                var entry = span[i];
                if (!entry.Name.HasValue)
                    continue;

                var name = entry.Name.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }

            return new GameBlacklistSnapshot(true, names.Count, maxCount, names);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "讀取遊戲內建黑名單清單失敗");
            return new GameBlacklistSnapshot(false, 0, 0, []);
        }
    }
}
