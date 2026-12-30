using System;
using System.Collections.Generic;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>單次進屋偵測評估結果。</summary>
public readonly record struct EntranceEvaluationResult(
    IReadOnlyList<HousePlayerInfo> NewlyEnteredPlayers,
    bool ShouldPlaySound)
{
    public static readonly EntranceEvaluationResult Empty = new([], false);
}

/// <summary>
/// 追蹤屋內既有玩家集合，偵測新進入房屋的玩家，
/// 並提供進屋初始暖機防誤觸與提示音冷卻機制。
/// </summary>
public sealed class PlayerEntranceDetector
{
    private readonly HashSet<uint> knownEntityIds = [];
    private DateTimeOffset? zoneEnteredAtUtc;
    private DateTimeOffset? lastSoundPlayedAtUtc;

    public void Reset()
    {
        this.knownEntityIds.Clear();
        this.zoneEnteredAtUtc = null;
        this.lastSoundPlayedAtUtc = null;
    }

    public EntranceEvaluationResult Evaluate(
        IReadOnlyList<HousePlayerInfo> currentPlayers,
        uint localPlayerEntityId,
        DateTimeOffset nowUtc,
        TimeSpan warmupDuration,
        TimeSpan soundCooldown)
    {
        var currentIds = new HashSet<uint>();
        List<HousePlayerInfo>? newlyEntered = null;

        var isInitialSnapshot = !this.zoneEnteredAtUtc.HasValue;
        if (isInitialSnapshot)
        {
            this.zoneEnteredAtUtc = nowUtc;
        }

        var effectiveWarmup = warmupDuration < TimeSpan.Zero ? TimeSpan.Zero : warmupDuration;
        var inWarmup = isInitialSnapshot || (nowUtc - this.zoneEnteredAtUtc!.Value) < effectiveWarmup;

        foreach (var player in currentPlayers)
        {
            var entityId = player.EntityId;
            if (!PlayerObjectFilter.IsValidNetworkedEntityId(entityId)
                || player.IsLocalPlayer
                || entityId == localPlayerEntityId
                || !PlayerObjectFilter.HasVisibleName(player.Name))
                continue;

            if (!currentIds.Add(entityId))
                continue;

            if (!inWarmup && !this.knownEntityIds.Contains(entityId))
            {
                newlyEntered ??= [];
                newlyEntered.Add(player);
            }
        }

        // 同步為目前屋內玩家集合，讓離屋後再次進屋的玩家可重新被偵測
        this.knownEntityIds.Clear();
        foreach (var id in currentIds)
        {
            this.knownEntityIds.Add(id);
        }

        if (newlyEntered == null || newlyEntered.Count == 0)
        {
            return EntranceEvaluationResult.Empty;
        }

        var effectiveCooldown = soundCooldown < TimeSpan.Zero ? TimeSpan.Zero : soundCooldown;
        var canPlaySound = !this.lastSoundPlayedAtUtc.HasValue
            || (nowUtc - this.lastSoundPlayedAtUtc.Value) >= effectiveCooldown;

        if (canPlaySound)
        {
            this.lastSoundPlayedAtUtc = nowUtc;
        }

        return new EntranceEvaluationResult(newlyEntered, canPlaySound);
    }
}
