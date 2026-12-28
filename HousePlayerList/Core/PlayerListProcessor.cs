using System;
using System.Collections.Generic;
using System.Linq;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>玩家清單的搜尋過濾與排序邏輯。</summary>
public static class PlayerListProcessor
{
    public static List<HousePlayerInfo> FilterAndSort(
        IEnumerable<HousePlayerInfo> players,
        string? searchQuery,
        PlayerSortMode sortMode,
        bool pinnedMarkedFirst)
    {
        var query = (searchQuery ?? string.Empty).Trim();
        IEnumerable<HousePlayerInfo> filtered = players;

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(p =>
                p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.HomeWorld.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.JobAbbreviation.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.JobName.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        IOrderedEnumerable<HousePlayerInfo> ordered = pinnedMarkedFirst
            ? filtered.OrderByDescending(p => p.IsMarked)
            : filtered.OrderBy(_ => 0);

        ordered = sortMode switch
        {
            PlayerSortMode.NameAsc => ordered
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Distance),
            PlayerSortMode.HeightDesc => ordered
                .ThenByDescending(p => p.HeightDelta)
                .ThenBy(p => p.Distance),
            PlayerSortMode.JobAsc => ordered
                .ThenBy(p => p.JobAbbreviation, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => ordered
                .ThenBy(p => p.Distance)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
        };

        return ordered.ToList();
    }
}
