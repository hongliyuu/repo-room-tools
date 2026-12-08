namespace RoomTools.Game;

internal enum PlayerLife
{
    Unknown,
    Alive,
    Dying,
    Dead,
}

internal enum ReviveResult
{
    Revived,
    HostRequired,
    OutsideRound,
    PlayerUnavailable,
    PlayerAlive,
    PlayerNotReady,
    RevivalLocationUnavailable,
    Unconfirmed,
}

internal enum RevivalLocation
{
    DeathHead,
    LevelSpawn,
    Teammate,
    ExtractionPoint,
    Truck,
}

internal readonly struct PlayerSummary
{
    internal PlayerSummary(int actorNumber, int avatarId, string name, bool isHost, PlayerLife life, bool canRevive,
        bool deathHeadSeen, bool deathHeadAppearing,
        int? ping, (int Current, int Max)? health, string? accountId, float? distance)
    {
        ActorNumber = actorNumber;
        AvatarId = avatarId;
        Name = name;
        IsHost = isHost;
        Life = life;
        CanRevive = canRevive;
        DeathHeadSeen = deathHeadSeen;
        DeathHeadAppearing = deathHeadAppearing;
        Ping = ping;
        Health = health;
        AccountId = accountId;
        Distance = distance;
    }

    internal int ActorNumber { get; }
    internal int AvatarId { get; }
    internal string Name { get; }
    internal bool IsHost { get; }
    internal PlayerLife Life { get; }
    internal bool CanRevive { get; }
    internal bool DeathHeadSeen { get; }
    internal bool DeathHeadAppearing { get; }
    internal int? Ping { get; }
    internal (int Current, int Max)? Health { get; }
    internal string? AccountId { get; }
    // 与本机的水平距离（米）；只有双方都在场且存活时有值。
    internal float? Distance { get; }
    internal bool NeedsHealing => Life == PlayerLife.Alive && Health is { } hp && hp.Current < hp.Max;
}
