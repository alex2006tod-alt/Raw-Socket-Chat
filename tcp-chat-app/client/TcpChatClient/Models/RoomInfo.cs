namespace TcpChatClient.Models;

public sealed class RoomInfo
{
    public string Name { get; init; } = string.Empty;
    public int UserCount { get; init; }
    public bool IsCurrent { get; init; }

    public string DisplayName => $"# {Name}";
    public string CountBadge => UserCount.ToString();
}
