using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TcpChatClient.Models;
using TcpChatClient.Networking;

namespace TcpChatClient;

public partial class MainWindow : Window
{
    private readonly ChatNetworkClient _network = new();
    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly ObservableCollection<RoomInfo> _rooms = new();
    private readonly ObservableCollection<UserInfo> _users = new();
    private readonly ObservableCollection<PollViewModel> _polls = new();

    private string _username = string.Empty;
    private string _currentRoom = string.Empty;
    private bool _isLoggedIn;
    private bool _isConnecting;
    private bool _suppressRoomSelection;

    public MainWindow()
    {
        InitializeComponent();

        MessagesItemsControl.ItemsSource = _messages;
        RoomsListBox.ItemsSource = _rooms;
        UsersListBox.ItemsSource = _users;
        PollsItemsControl.ItemsSource = _polls;

        _network.LineReceived += OnNetworkLineReceived;
        _network.Disconnected += OnNetworkDisconnected;

        Closing += MainWindow_Closing;

        AppendSystemMessage("Welcome! Enter your WSL Ubuntu IP (from 'hostname -I'), port 5000, and a unique username, then click Connect.");
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_network.IsConnected)
        {
            _ = _network.SendLineAsync("QUIT");
        }
        _network.Dispose();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoggedIn || _network.IsConnected)
        {
            await DisconnectUserAsync();
            return;
        }

        await ConnectAndLoginAsync();
    }

    private async void ConnectFields_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_isLoggedIn && !_isConnecting)
        {
            await ConnectAndLoginAsync();
            e.Handled = true;
        }
    }

    private async Task ConnectAndLoginAsync()
    {
        if (_isConnecting)
            return;

        string host = HostTextBox.Text.Trim();
        string username = UsernameTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(host))
        {
            AppendErrorMessage("Please enter the server IP address.");
            return;
        }

        if (!int.TryParse(PortTextBox.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            AppendErrorMessage("Please enter a valid port number (1-65535).");
            return;
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            AppendErrorMessage("Please enter a username.");
            return;
        }

        _isConnecting = true;
        SetConnectionUiState(connecting: true, connected: false);
        AppendSystemMessage($"Connecting to {host}:{port} as '{username}'...");

        try
        {
            await _network.ConnectAsync(host, port);
            await _network.SendLineAsync(Protocol.Encode("LOGIN", username));
        }
        catch (Exception ex)
        {
            _isConnecting = false;
            SetConnectionUiState(connecting: false, connected: false);
            AppendErrorMessage($"Could not connect to {host}:{port} — {ex.Message}");
        }
    }

    private async Task DisconnectUserAsync()
    {
        try
        {
            if (_network.IsConnected)
                await _network.SendLineAsync("QUIT");
        }
        catch
        {
            // Ignore write errors during shutdown
        }
        finally
        {
            _network.Disconnect(raiseEvent: true, reason: "Disconnected by user.");
        }
    }

    private void OnNetworkLineReceived(string rawLine)
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        try
        {
            Dispatcher.Invoke(() => ProcessServerLine(rawLine));
        }
        catch (TaskCanceledException)
        {
            // Window closing
        }
    }

    private void OnNetworkDisconnected(string reason)
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        try
        {
            Dispatcher.Invoke(() =>
            {
                bool wasActive = _isLoggedIn || _isConnecting;
                _isLoggedIn = false;
                _isConnecting = false;
                _username = string.Empty;
                _currentRoom = string.Empty;

                _rooms.Clear();
                _users.Clear();
                _polls.Clear();
                UpdatePollsHeader();
                OnlineUsersHeader.Text = "ONLINE USERS (0)";

                SetConnectionUiState(connecting: false, connected: false);
                if (wasActive)
                    AppendSystemMessage(reason);
            });
        }
        catch (TaskCanceledException)
        {
            // Window closing
        }
    }

    private void ProcessServerLine(string rawLine)
    {
        List<string> fields = Protocol.Decode(rawLine);
        if (fields.Count == 0)
            return;

        string command = fields[0].ToUpperInvariant();
        switch (command)
        {
            case "LOGIN_OK" when fields.Count >= 3:
                _isConnecting = false;
                _isLoggedIn = true;
                _username = fields[1];
                _currentRoom = fields[2];
                _polls.Clear();
                UpdatePollsHeader();
                SetConnectionUiState(connecting: false, connected: true);
                AppendSystemMessage($"Logged in as '{_username}' in #{_currentRoom}. Type /help to see commands.");
                MessageInputBox.Focus();
                break;

            case "JOIN_OK" when fields.Count >= 2:
                _currentRoom = fields[1];
                _polls.Clear();
                UpdatePollsHeader();
                UpdateRoomHeader();
                HighlightCurrentRoom();
                break;

            case "ROOM_LIST" when fields.Count >= 2:
                HandleRoomList(fields);
                break;

            case "USER_LIST" when fields.Count >= 2:
                HandleUserList(fields);
                break;

            case "MSG" when fields.Count >= 5:
            {
                string ts = fields[1];
                string room = fields[2];
                string sender = fields[3];
                string text = fields[4];
                bool isOwn = string.Equals(sender, _username, StringComparison.OrdinalIgnoreCase);

                AddChatMessage(new ChatMessage
                {
                    Kind = isOwn ? ChatMessageKind.OwnRegular : ChatMessageKind.Regular,
                    Timestamp = ts,
                    Header = isOwn ? $"{sender} (you)" : sender,
                    Badge = string.Equals(room, _currentRoom, StringComparison.OrdinalIgnoreCase) ? string.Empty : $"#{room}",
                    Body = text
                });
                break;
            }

            case "DM" when fields.Count >= 5:
            {
                string ts = fields[1];
                string sender = fields[2];
                string target = fields[3];
                string text = fields[4];

                AddChatMessage(new ChatMessage
                {
                    Kind = ChatMessageKind.DirectMessage,
                    Timestamp = ts,
                    Badge = "DM",
                    Header = $"{sender} → {target}",
                    Body = text
                });
                break;
            }

            case "SYS" when fields.Count >= 4:
            {
                string ts = fields[1];
                string text = fields[3];
                AddChatMessage(new ChatMessage
                {
                    Kind = ChatMessageKind.System,
                    Timestamp = ts,
                    Badge = "SYS",
                    Header = "System",
                    Body = text
                });
                break;
            }

            case "POLL_UPDATE" when fields.Count >= 7:
                HandlePollUpdate(fields);
                break;

            case "POLL_VOTED" when fields.Count >= 3:
                if (int.TryParse(fields[1], out int votedPollId) &&
                    int.TryParse(fields[2], out int votedIndex))
                {
                    var poll = _polls.FirstOrDefault(p => p.PollId == votedPollId);
                    if (poll is not null)
                        poll.SelectedOptionIndex = votedIndex;
                }
                break;

            case "ERROR" when fields.Count >= 2:
                AppendErrorMessage(fields[1]);
                if (!_isLoggedIn && _isConnecting)
                {
                    // Login rejected (e.g. duplicate username) — disconnect cleanly so user can retry
                    _network.Disconnect(raiseEvent: true, reason: "Login rejected. Change username and try again.");
                }
                break;
        }
    }

    private void HandleRoomList(List<string> fields)
    {
        if (!int.TryParse(fields[1], out int count))
            return;

        _suppressRoomSelection = true;
        try
        {
            _rooms.Clear();
            int idx = 2;
            for (int i = 0; i < count && idx + 1 < fields.Count; i++, idx += 2)
            {
                string name = fields[idx];
                int.TryParse(fields[idx + 1], out int members);
                _rooms.Add(new RoomInfo
                {
                    Name = name,
                    UserCount = members,
                    IsCurrent = string.Equals(name, _currentRoom, StringComparison.OrdinalIgnoreCase)
                });
            }
            HighlightCurrentRoom();
        }
        finally
        {
            _suppressRoomSelection = false;
        }
    }

    private void HandleUserList(List<string> fields)
    {
        if (!int.TryParse(fields[1], out int count))
            return;

        _users.Clear();
        int idx = 2;
        for (int i = 0; i < count && idx + 1 < fields.Count; i++, idx += 2)
        {
            string name = fields[idx];
            string room = fields[idx + 1];
            _users.Add(new UserInfo
            {
                Username = name,
                Room = room,
                IsSelf = string.Equals(name, _username, StringComparison.OrdinalIgnoreCase)
            });
        }
        OnlineUsersHeader.Text = $"ONLINE USERS ({_users.Count})";
    }

    private void HandlePollUpdate(List<string> fields)
    {
        if (!int.TryParse(fields[1], out int pollId) ||
            !int.TryParse(fields[5], out int totalVotes) ||
            !int.TryParse(fields[6], out int optionCount))
        {
            return;
        }

        string room = fields[2];
        if (!string.Equals(room, _currentRoom, StringComparison.OrdinalIgnoreCase))
            return;

        string creator = fields[3];
        string question = fields[4];

        var optionData = new List<(string Text, int Votes)>(optionCount);
        int idx = 7;
        for (int i = 0; i < optionCount && idx + 1 < fields.Count; i++, idx += 2)
        {
            string optText = fields[idx];
            int.TryParse(fields[idx + 1], out int optVotes);
            optionData.Add((optText, optVotes));
        }

        var existing = _polls.FirstOrDefault(p => p.PollId == pollId);
        if (existing is null)
        {
            existing = new PollViewModel
            {
                PollId = pollId,
                Room = room,
                Creator = creator,
                Question = question
            };
            existing.UpdateOptions(optionData, totalVotes);
            _polls.Insert(0, existing);
        }
        else
        {
            existing.UpdateOptions(optionData, totalVotes);
        }

        UpdatePollsHeader();
    }

    private async void RoomsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRoomSelection || !_isLoggedIn)
            return;

        if (RoomsListBox.SelectedItem is RoomInfo room &&
            !string.Equals(room.Name, _currentRoom, StringComparison.OrdinalIgnoreCase))
        {
            await _network.SendLineAsync(Protocol.Encode("JOIN_ROOM", room.Name));
        }
    }

    private void UsersListBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isLoggedIn)
            return;

        if (UsersListBox.SelectedItem is UserInfo user)
        {
            if (!user.IsSelf)
            {
                MessageInputBox.Text = $"/dm {user.Username} ";
                MessageInputBox.Focus();
                MessageInputBox.CaretIndex = MessageInputBox.Text.Length;
            }
            UsersListBox.SelectedItem = null;
        }
    }

    private async void NewRoomButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isLoggedIn)
            return;

        var dialog = new CreateRoomDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await _network.SendLineAsync(Protocol.Encode("CREATE_ROOM", dialog.RoomName));
        }
    }

    private async void CreatePollButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isLoggedIn)
            return;

        var dialog = new CreatePollDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var packetFields = new List<string> { "POLL_CREATE", dialog.PollQuestion };
            packetFields.AddRange(dialog.PollOptions);
            await _network.SendLineAsync(Protocol.Encode(packetFields));
        }
    }

    private async void PollOptionButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isLoggedIn)
            return;

        if (sender is Button { Tag: PollOptionViewModel option })
        {
            await _network.SendLineAsync(Protocol.Encode(
                "POLL_VOTE",
                option.PollId.ToString(),
                option.Index.ToString()));
        }
    }

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        ShowHelpMessage();
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        await SendCurrentInputAsync();
    }

    private async void MessageInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await SendCurrentInputAsync();
            e.Handled = true;
        }
    }

    private async Task SendCurrentInputAsync()
    {
        string text = MessageInputBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        MessageInputBox.Clear();

        if (text.Equals("/help", StringComparison.OrdinalIgnoreCase))
        {
            ShowHelpMessage();
            return;
        }

        if (!_isLoggedIn)
        {
            AppendErrorMessage("Connect to a server first.");
            return;
        }

        if (text.StartsWith("/dm ", StringComparison.OrdinalIgnoreCase))
        {
            string rest = text[4..].Trim();
            int spaceIdx = rest.IndexOf(' ');
            if (spaceIdx <= 0 || spaceIdx >= rest.Length - 1)
            {
                AppendErrorMessage("Usage: /dm <username> <message>");
                return;
            }
            string target = rest[..spaceIdx].Trim();
            string body = rest[(spaceIdx + 1)..].Trim();
            await _network.SendLineAsync(Protocol.Encode("DM", target, body));
            return;
        }

        if (text.StartsWith("/poll ", StringComparison.OrdinalIgnoreCase))
        {
            string rest = text[6..].Trim();
            var parts = rest.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count < 3)
            {
                AppendErrorMessage("Usage: /poll <question>|<option1>|<option2>[|<option3>...]");
                return;
            }
            var fields = new List<string> { "POLL_CREATE" };
            fields.AddRange(parts);
            await _network.SendLineAsync(Protocol.Encode(fields));
            return;
        }

        if (text.StartsWith("/vote ", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = text[6..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out int pollId) || !int.TryParse(parts[1], out int optNum) || optNum < 1)
            {
                AppendErrorMessage("Usage: /vote <pollId> <optionNumber (1-based)>");
                return;
            }
            await _network.SendLineAsync(Protocol.Encode("POLL_VOTE", pollId.ToString(), (optNum - 1).ToString()));
            return;
        }

        if (text.StartsWith("/join ", StringComparison.OrdinalIgnoreCase))
        {
            string room = text[6..].Trim();
            if (!string.IsNullOrEmpty(room))
                await _network.SendLineAsync(Protocol.Encode("JOIN_ROOM", room));
            return;
        }

        if (text.StartsWith("/create ", StringComparison.OrdinalIgnoreCase))
        {
            string room = text[8..].Trim();
            if (!string.IsNullOrEmpty(room))
                await _network.SendLineAsync(Protocol.Encode("CREATE_ROOM", room));
            return;
        }

        if (text.Equals("/quit", StringComparison.OrdinalIgnoreCase))
        {
            await DisconnectUserAsync();
            return;
        }

        await _network.SendLineAsync(Protocol.Encode("MSG", text));
    }

    private void SetConnectionUiState(bool connecting, bool connected)
    {
        HostTextBox.IsEnabled = !connecting && !connected;
        PortTextBox.IsEnabled = !connecting && !connected;
        UsernameTextBox.IsEnabled = !connecting && !connected;

        MessageInputBox.IsEnabled = connected;
        SendButton.IsEnabled = connected;
        NewRoomButton.IsEnabled = connected;
        NewPollButton.IsEnabled = connected;
        HeaderCreatePollButton.IsEnabled = connected;

        if (connecting)
        {
            StatusDot.Fill = (Brush)FindResource("AccentAmber");
            StatusText.Text = "Connecting...";
            ConnectButton.Content = "Cancel";
            ConnectButton.Style = (Style)FindResource("SecondaryButton");
        }
        else if (connected)
        {
            StatusDot.Fill = (Brush)FindResource("AccentGreen");
            StatusText.Text = $"Connected as {_username}";
            ConnectButton.Content = "Disconnect";
            ConnectButton.Style = (Style)FindResource("DangerButton");
            UpdateRoomHeader();
        }
        else
        {
            StatusDot.Fill = (Brush)FindResource("AccentRed");
            StatusText.Text = "Disconnected";
            ConnectButton.Content = "Connect";
            ConnectButton.Style = (Style)FindResource("PrimaryButton");
            CurrentRoomTitle.Text = "# not connected";
            CurrentRoomSubtitle.Text = "Connect to start chatting";
        }
    }

    private void UpdateRoomHeader()
    {
        CurrentRoomTitle.Text = $"# {_currentRoom}";
        CurrentRoomSubtitle.Text = $"Signed in as {_username} · Raw TCP Socket";
    }

    private void HighlightCurrentRoom()
    {
        _suppressRoomSelection = true;
        try
        {
            RoomsListBox.SelectedItem = _rooms.FirstOrDefault(
                r => string.Equals(r.Name, _currentRoom, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressRoomSelection = false;
        }
    }

    private void UpdatePollsHeader()
    {
        PollsHeaderText.Text = $"LIVE POLLS ({_polls.Count})";
        NoPollsHint.Visibility = _polls.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddChatMessage(ChatMessage msg)
    {
        _messages.Add(msg);
        ChatScrollViewer.ScrollToEnd();
    }

    private void AppendSystemMessage(string text)
    {
        AddChatMessage(new ChatMessage
        {
            Kind = ChatMessageKind.System,
            Timestamp = DateTime.Now.ToString("HH:mm:ss"),
            Badge = "SYS",
            Header = "System",
            Body = text
        });
    }

    private void AppendErrorMessage(string text)
    {
        AddChatMessage(new ChatMessage
        {
            Kind = ChatMessageKind.Error,
            Timestamp = DateTime.Now.ToString("HH:mm:ss"),
            Badge = "ERR",
            Header = "Error",
            Body = text
        });
    }

    private void ShowHelpMessage()
    {
        AppendSystemMessage(
            "Commands:\n" +
            "  /dm <user> <message>              Send a private direct message (or click a user in the sidebar)\n" +
            "  /poll <question>|<opt1>|<opt2>    Create a live poll in the current room (or click '+ Create Poll')\n" +
            "  /vote <pollId> <optionNumber>     Vote in a poll by 1-based option number (or click an option card)\n" +
            "  /create <room>                    Create and join a new chat room\n" +
            "  /join <room>                      Switch to an existing room\n" +
            "  /quit                             Disconnect from the server");
    }
}
