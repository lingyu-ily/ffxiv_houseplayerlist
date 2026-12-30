using System.Numerics;

namespace HousePlayerList.Models;

/// <summary>目標玩家相對於本地玩家的樓層高低關係。</summary>
public enum FloorRelation
{
    Same = 0,
    Above = 1,
    Below = 2,
}

/// <summary>玩家列表排序模式。</summary>
public enum PlayerSortMode
{
    DistanceAsc = 0,
    NameAsc = 1,
    HeightDesc = 2,
    JobAsc = 3,
}

/// <summary>目前所在的房屋空間類型。</summary>
public enum HousingZoneKind
{
    None = 0,
    Indoor = 1,
    Workshop = 2,
    Outdoor = 3,
    DebugAnywhere = 4,
}

/// <summary>房屋內單一玩家的即時資訊快照。</summary>
public sealed class HousePlayerInfo
{
    public uint EntityId { get; init; }
    public ulong GameObjectId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string HomeWorld { get; init; } = string.Empty;
    public string JobAbbreviation { get; init; } = string.Empty;
    public string JobName { get; init; } = string.Empty;
    public Vector3 Position { get; init; }
    public float Rotation { get; init; }
    public float Distance { get; init; }
    public float HeightDelta { get; init; }
    public FloorRelation FloorRelation { get; init; }
    public bool IsLocalPlayer { get; init; }
    public bool IsTarget { get; init; }
    public bool IsMarked { get; init; }
    public uint OnlineStatusId { get; init; }
    public string OnlineStatusName { get; init; } = string.Empty;
    public ulong AccountId { get; init; }
    public ulong ContentId { get; init; }
    public BlockMatchInfo BlockMatch { get; init; } = BlockMatchInfo.None;
    public EvictionStatus EvictionStatus { get; init; } = EvictionStatus.None;
    public GameBlacklistActionStatus BlacklistActionStatus { get; init; } = GameBlacklistActionStatus.None;
    public bool IsBlocked => this.BlockMatch.IsBlocked;
}
