using System.Windows;

namespace TcpChatClient;

public partial class CreateRoomDialog : Window
{
    public string RoomName { get; private set; } = string.Empty;

    public CreateRoomDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => RoomNameTextBox.Focus();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string value = RoomNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            MessageBox.Show(this, "Please enter a room name.", "Validation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RoomName = value;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
