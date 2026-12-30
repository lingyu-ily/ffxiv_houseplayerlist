using System;

namespace HousePlayerList.Models;

/// <summary>封鎖名單比對命中來源（可同時命中自訂名單與遊戲內建黑名單）。</summary>
[Flags]
public enum BlockMatchSource
{
    None = 0,
    CustomPreBlock = 1 << 0,
    GameBlacklistByAccount = 1 << 1,
    GameBlacklistByContentId = 1 << 2,
}

/// <summary>單一封鎖目標在目前房屋停留期間的驅離狀態。</summary>
public enum EvictionStatus
{
    None = 0,
    Queued = 1,
    InProgress = 2,
    AwaitingManualConfirm = 3,
    Succeeded = 4,
    CoolingDown = 5,
    SkippedNoPermission = 6,
    SkippedManually = 7,
    WaitingForAfk = 8,
}

/// <summary>單一封鎖目標在目前停留期間同步加入遊戲黑名單的狀態。</summary>
public enum GameBlacklistActionStatus
{
    None = 0,
    AlreadyBlacklisted = 1,
    Queued = 2,
    InProgress = 3,
    AwaitingManualConfirm = 4,
    Succeeded = 5,
    CoolingDown = 6,
    SkippedUnavailable = 7,
    SkippedManually = 8,
    WaitingForAfk = 9,
}

/// <summary>自訂預先封鎖名單項目。</summary>
[Serializable]
public sealed class PreBlockEntry
{
    public string Name { get; set; } = string.Empty;
    public string HomeWorld { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>標準顯示鍵值（名稱 或 名稱@伺服器）。</summary>
    public string DisplayTarget => string.IsNullOrWhiteSpace(this.HomeWorld)
        ? this.Name
        : $"{this.Name}@{this.HomeWorld}";
}

/// <summary>對單一玩家執行預先封鎖與遊戲黑名單比對後的結果。</summary>
public readonly record struct BlockMatchInfo(
    BlockMatchSource Source,
    PreBlockEntry? MatchedEntry)
{
    public static readonly BlockMatchInfo None = new(BlockMatchSource.None, null);

    public bool IsBlocked => this.Source != BlockMatchSource.None;
    public bool IsCustomPreBlocked => (this.Source & BlockMatchSource.CustomPreBlock) != 0;
    public bool IsGameBlacklisted =>
        (this.Source & (BlockMatchSource.GameBlacklistByAccount | BlockMatchSource.GameBlacklistByContentId)) != 0;

    public string Note => this.MatchedEntry?.Note ?? string.Empty;

    public string SourceSummary
    {
        get
        {
            if (!this.IsBlocked)
                return string.Empty;

            var custom = this.IsCustomPreBlocked;
            var game = this.IsGameBlacklisted;
            if (custom && game)
                return "預先封鎖 + 遊戲黑名單";
            if (custom)
                return "預先封鎖名單";
            if ((this.Source & BlockMatchSource.GameBlacklistByAccount) != 0)
                return "遊戲黑名單（同帳號）";
            return "遊戲黑名單";
        }
    }
}
