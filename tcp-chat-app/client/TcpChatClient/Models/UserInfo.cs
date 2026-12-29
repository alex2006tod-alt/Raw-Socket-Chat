namespace TcpChatClient.Models;

public sealed class UserInfo
{
    public string Username { get; init; } = string.Empty;
    public string Room { get; init; } = string.Empty;
    public bool IsSelf { get; init; }

    public string DisplayName => IsSelf ? $"{Username} (you)" : Username;
    public string RoomLabel => string.IsNullOrEmpty(Room) ? string.Empty : $"#{Room}";
}
