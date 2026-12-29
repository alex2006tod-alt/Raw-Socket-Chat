using System.Windows;
using System.Windows.Input;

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
        Submit();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void RoomNameTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Submit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }

    private void Submit()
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
}
