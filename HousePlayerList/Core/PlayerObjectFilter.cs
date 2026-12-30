using System.Collections.Generic;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>過濾 IObjectTable 中的非連線、客戶端預覽或未初始化完成的玩家物件。</summary>
public static class PlayerObjectFilter
{
    /// <summary>FFXIV 非連線（client-side / 無效）物件的 EntityId 哨兵值。</summary>
    public const uint NonNetworkedEntityId = 0xE000_0000u;

    /// <summary>CharacterManager 連線角色物件槽位的最大 ObjectIndex（[0, 199]；200 起為 ClientObjects）。</summary>
    public const int MaxCharacterManagerObjectIndex = 199;

    public static bool IsValidNetworkedEntityId(uint entityId) =>
        entityId != 0 && entityId != NonNetworkedEntityId;

    public static bool IsNetworkedCharacterSlot(int objectIndex) =>
        objectIndex >= 0 && objectIndex <= MaxCharacterManagerObjectIndex;

    public static bool HasVisibleName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        foreach (var ch in name)
        {
            if (!char.IsWhiteSpace(ch) && !char.IsControl(ch))
                return true;
        }

        return false;
    }

    public static bool IsTrackablePlayer(int objectIndex, uint entityId, string? name) =>
        IsNetworkedCharacterSlot(objectIndex)
        && IsValidNetworkedEntityId(entityId)
        && HasVisibleName(name);

    public static string FormatEnteredPlayerNames(IEnumerable<HousePlayerInfo> enteredPlayers)
    {
        var names = new List<string>();
        foreach (var player in enteredPlayers)
        {
            var trimmed = player.Name?.Trim('\0', ' ', '\t', '\r', '\n');
            if (HasVisibleName(trimmed))
            {
                names.Add(trimmed!);
            }
        }

        return names.Count == 0 ? string.Empty : string.Join("、", names);
    }
}
