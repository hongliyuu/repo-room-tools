namespace RoomTools.Features.Players;

internal readonly struct PlayerSummary
{
    public PlayerSummary(string name, bool isHost)
    {
        Name = name;
        IsHost = isHost;
    }

    public string Name { get; }
    public bool IsHost { get; }
}
