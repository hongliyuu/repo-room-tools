namespace RoomTools.Features.Players;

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
    Unconfirmed,
}

internal readonly struct PlayerSummary
{
    internal PlayerSummary(int actorNumber, int avatarId, string name, bool isHost, PlayerLife life, bool canRevive)
    {
        ActorNumber = actorNumber;
        AvatarId = avatarId;
        Name = name;
        IsHost = isHost;
        Life = life;
        CanRevive = canRevive;
    }

    internal int ActorNumber { get; }
    internal int AvatarId { get; }
    internal string Name { get; }
    internal bool IsHost { get; }
    internal PlayerLife Life { get; }
    internal bool CanRevive { get; }
}
