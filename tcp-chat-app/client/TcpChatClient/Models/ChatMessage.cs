using System.Windows.Media;

namespace TcpChatClient.Models;

public enum ChatMessageKind
{
    Regular,
    OwnRegular,
    DirectMessage,
    System,
    Error
}

public sealed class ChatMessage
{
    private static readonly SolidColorBrush RegularBg = Freeze(new SolidColorBrush(Color.FromRgb(0x23, 0x26, 0x33)));
    private static readonly SolidColorBrush OwnBg = Freeze(new SolidColorBrush(Color.FromRgb(0x1E, 0x2F, 0x45)));
    private static readonly SolidColorBrush DmBg = Freeze(new SolidColorBrush(Color.FromRgb(0x2D, 0x21, 0x42)));
    private static readonly SolidColorBrush SysBg = Freeze(new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x29)));
    private static readonly SolidColorBrush ErrBg = Freeze(new SolidColorBrush(Color.FromRgb(0x3D, 0x1D, 0x24)));

    private static readonly SolidColorBrush RegularAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
    private static readonly SolidColorBrush OwnAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)));
    private static readonly SolidColorBrush DmAccent = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0x84, 0xFC)));
    private static readonly SolidColorBrush SysAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)));
    private static readonly SolidColorBrush ErrAccent = Freeze(new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)));

    private static readonly SolidColorBrush NormalText = Freeze(new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)));
    private static readonly SolidColorBrush MutedText = Freeze(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)));
    private static readonly SolidColorBrush ErrorText = Freeze(new SolidColorBrush(Color.FromRgb(0xFE, 0xCA, 0xCA)));

    public ChatMessageKind Kind { get; init; }
    public string Timestamp { get; init; } = string.Empty;
    public string Header { get; init; } = string.Empty;
    public string Badge { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;

    public bool HasBadge => !string.IsNullOrEmpty(Badge);

    public Brush BackgroundBrush => Kind switch
    {
        ChatMessageKind.OwnRegular => OwnBg,
        ChatMessageKind.DirectMessage => DmBg,
        ChatMessageKind.System => SysBg,
        ChatMessageKind.Error => ErrBg,
        _ => RegularBg
    };

    public Brush AccentBrush => Kind switch
    {
        ChatMessageKind.OwnRegular => OwnAccent,
        ChatMessageKind.DirectMessage => DmAccent,
        ChatMessageKind.System => SysAccent,
        ChatMessageKind.Error => ErrAccent,
        _ => RegularAccent
    };

    public Brush BodyBrush => Kind switch
    {
        ChatMessageKind.System => MutedText,
        ChatMessageKind.Error => ErrorText,
        _ => NormalText
    };

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
