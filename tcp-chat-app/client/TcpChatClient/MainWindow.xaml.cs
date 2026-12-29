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
    private static readonly int[] ReconnectDelaysSeconds = [1, 2, 4, 8, 15];

    private readonly ChatNetworkClient _network = new();
    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly ObservableCollection<RoomInfo> _rooms = new();
    private readonly ObservableCollection<UserInfo> _users = new();
    private readonly ObservableCollection<PollViewModel> _polls = new();

    private CancellationTokenSource? _connectCts;
    private CancellationTokenSource? _reconnectCts;
    private TaskCompletionSource<bool>? _loginAttemptTcs;
    private string _username = string.Empty;
    private string _currentRoom = string.Empty;
    private string _lastHost = string.Empty;
    private int _lastPort;
    private string _lastUsername = string.Empty;
    private string _lastRoom = string.Empty;
    private bool _isLoggedIn;
    private bool _isConnecting;
    private bool _isReconnecting;
    private bool _intentionalDisconnect;
    private bool _loginRejected;
    private bool _isClosing;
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
        _isClosing = true;
        _intentionalDisconnect = true;
        CancelPendingConnect();
        CancelPendingReconnect();
        _network.Dispose();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isReconnecting)
        {
            _intentionalDisconnect = true;
            CancelPendingReconnect();
            _network.Disconnect(raiseEvent: false);
            return;
        }

        if (_isConnecting)
        {
            _intentionalDisconnect = true;
            CancelPendingConnect();
            _network.Disconnect(raiseEvent: true, reason: "Connection cancelled.");
            return;
        }

        if (_isLoggedIn || _network.IsConnected)
        {
            await DisconnectUserAsync();
            return;
        }

        await ConnectAndLoginAsync();
    }

    private async void ConnectFields_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_isLoggedIn && !_isConnecting && !_isReconnecting)
        {
            await ConnectAndLoginAsync();
            e.Handled = true;
        }
    }

    private async Task ConnectAndLoginAsync()
    {
        if (_isConnecting || _isReconnecting)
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

        _intentionalDisconnect = false;
        _loginRejected = false;
        _lastHost = host;
        _lastPort = port;
        _lastUsername = username;
        _lastRoom = string.Empty;

        _isConnecting = true;
        CancelPendingConnect();
        CancelPendingReconnect();
        var connectCts = new CancellationTokenSource();
        _connectCts = connectCts;

        SetConnectionUiState(connecting: true, connected: false);
        AppendSystemMessage($"Connecting to {host}:{port} as '{username}'...");

        try
        {
            await _network.ConnectAsync(host, port, cancellationToken: connectCts.Token);
            await _network.SendLineAsync(Protocol.Encode("LOGIN", username));
        }
        catch (OperationCanceledException)
        {
            _isConnecting = false;
            SetConnectionUiState(connecting: false, connected: false);
        }
        catch (Exception ex)
        {
            _isConnecting = false;
            SetConnectionUiState(connecting: false, connected: false);
            AppendErrorMessage($"Could not connect to {host}:{port} — {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_connectCts, connectCts))
                _connectCts = null;
            connectCts.Dispose();
        }
    }

    private void CancelPendingConnect()
    {
        var cts = Interlocked.Exchange(ref _connectCts, null);
        if (cts is null)
            return;

        try { cts.Cancel(); } catch (ObjectDisposedException) { /* ignore */ }
    }

    private void CancelPendingReconnect()
    {
        var cts = Interlocked.Exchange(ref _reconnectCts, null);
        if (cts is null)
            return;

        try { cts.Cancel(); } catch (ObjectDisposedException) { /* ignore */ }
    }

    private async Task DisconnectUserAsync()
    {
        _intentionalDisconnect = true;
        CancelPendingConnect();
        CancelPendingReconnect();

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

    private async Task RunAutoReconnectLoopAsync()
    {
        if (_isReconnecting || _intentionalDisconnect || _isClosing)
            return;

        _isReconnecting = true;
        _loginRejected = false;

        CancelPendingReconnect();
        var reconnectCts = new CancellationTokenSource();
        _reconnectCts = reconnectCts;

        int maxAttempts = ReconnectDelaysSeconds.Length;

        try
        {
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                reconnectCts.Token.ThrowIfCancellationRequested();

                SetReconnectingUiState(attempt, maxAttempts);

                int delaySec = ReconnectDelaysSeconds[attempt - 1];
                await Task.Delay(TimeSpan.FromSeconds(delaySec), reconnectCts.Token);

                var loginTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _loginAttemptTcs = loginTcs;

                try
                {
                    await _network.ConnectAsync(_lastHost, _lastPort, cancellationToken: reconnectCts.Token);
                    await _network.SendLineAsync(Protocol.Encode("LOGIN", _lastUsername));

                    using var loginTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(reconnectCts.Token);
                    loginTimeoutCts.CancelAfter(5_000);

                    bool loggedIn = await loginTcs.Task.WaitAsync(loginTimeoutCts.Token);
                    if (loggedIn)
                    {
                        return;
                    }

                    if (_intentionalDisconnect || reconnectCts.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(reconnectCts.Token);
                    }
                }
                catch (OperationCanceledException) when (reconnectCts.IsCancellationRequested || _intentionalDisconnect)
                {
                    throw;
                }
                catch (Exception)
                {
                    _network.Disconnect(raiseEvent: false);
                }
                finally
                {
                    if (ReferenceEquals(_loginAttemptTcs, loginTcs))
                        _loginAttemptTcs = null;
                }
            }

            _isReconnecting = false;
            SetConnectionUiState(connecting: false, connected: false);
            AppendSystemMessage($"Could not reconnect after {maxAttempts} attempts. Click Connect to try again.");
        }
        catch (OperationCanceledException)
        {
            _isReconnecting = false;
            if (!_isClosing)
            {
                SetConnectionUiState(connecting: false, connected: false);
                if (_loginRejected)
                {
                    AppendSystemMessage("Login rejected. Change username and try again.");
                }
                else
                {
                    AppendSystemMessage("Reconnection cancelled.");
                }
            }
        }
        finally
        {
            if (ReferenceEquals(_reconnectCts, reconnectCts))
                _reconnectCts = null;
            reconnectCts.Dispose();

            if (!_isLoggedIn)
                _isReconnecting = false;
        }
    }

    private void InvokeOnUi(Action action)
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        _ = Dispatcher.InvokeAsync(action);
    }

    private void OnNetworkLineReceived(string rawLine) =>
        InvokeOnUi(() => ProcessServerLine(rawLine));

    private void OnNetworkDisconnected(string reason) =>
        InvokeOnUi(() =>
        {
            bool wasLoggedIn = _isLoggedIn;
            bool wasConnecting = _isConnecting;
            _isLoggedIn = false;
            _isConnecting = false;
            _username = string.Empty;
            _currentRoom = string.Empty;

            _rooms.Clear();
            _users.Clear();
            _polls.Clear();
            UpdatePollsHeader();
            OnlineUsersHeader.Text = "ONLINE USERS (0)";

            _loginAttemptTcs?.TrySetResult(false);

            if (_isReconnecting)
                return;

            if (wasLoggedIn && !_intentionalDisconnect && !_isClosing &&
                !string.IsNullOrWhiteSpace(_lastHost) &&
                _lastPort > 0 &&
                !string.IsNullOrWhiteSpace(_lastUsername))
            {
                AppendSystemMessage($"{reason} Attempting to reconnect...");
                _ = RunAutoReconnectLoopAsync();
                return;
            }

            SetConnectionUiState(connecting: false, connected: false);
            if (wasLoggedIn || wasConnecting)
                AppendSystemMessage(reason);
        });

    private void ProcessServerLine(string rawLine)
    {
        List<string> fields = Protocol.Decode(rawLine);
        if (fields.Count == 0)
            return;

        string command = fields[0].ToUpperInvariant();
        switch (command)
        {
            case "LOGIN_OK" when fields.Count >= 3:
            {
                if (_intentionalDisconnect)
                    return;

                bool wasReconnecting = _isReconnecting;
                _isConnecting = false;
                _isReconnecting = false;
                _isLoggedIn = true;
                _username = fields[1];
                _lastUsername = _username;
                _currentRoom = fields[2];

                string roomToRejoin = (!string.IsNullOrWhiteSpace(_lastRoom) &&
                                       !string.Equals(_lastRoom, _currentRoom, StringComparison.OrdinalIgnoreCase))
                    ? _lastRoom
                    : string.Empty;
                _lastRoom = _currentRoom;

                _polls.Clear();
                UpdatePollsHeader();
                SetConnectionUiState(connecting: false, connected: true);

                if (wasReconnecting)
                {
                    AppendSystemMessage(string.IsNullOrEmpty(roomToRejoin)
                        ? $"Reconnected as '{_username}' in #{_currentRoom}."
                        : $"Reconnected as '{_username}'. Returning to #{roomToRejoin}...");
                }
                else
                {
                    AppendSystemMessage($"Logged in as '{_username}' in #{_currentRoom}. Type /help to see commands.");
                }

                _loginAttemptTcs?.TrySetResult(true);
                MessageInputBox.Focus();

                if (!string.IsNullOrEmpty(roomToRejoin))
                {
                    _ = _network.SendLineAsync(Protocol.Encode("JOIN_ROOM", roomToRejoin));
                }
                break;
            }

            case "JOIN_OK" when fields.Count >= 2:
                _currentRoom = fields[1];
                _lastRoom = _currentRoom;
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

            case "HISTORY" when fields.Count >= 5:
            {
                string ts = fields[1];
                string room = fields[2];
                string sender = fields[3];
                string text = fields[4];
                bool isOwn = string.Equals(sender, _username, StringComparison.OrdinalIgnoreCase);
                string badge = string.Equals(room, _currentRoom, StringComparison.OrdinalIgnoreCase)
                    ? "HIST"
                    : $"#{room} · HIST";

                AddChatMessage(new ChatMessage
                {
                    Kind = isOwn ? ChatMessageKind.OwnHistory : ChatMessageKind.History,
                    Timestamp = ts,
                    Header = isOwn ? $"{sender} (you)" : sender,
                    Badge = badge,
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
                if (!_isLoggedIn && (_isConnecting || _isReconnecting))
                {
                    // Login rejected (e.g. duplicate username) — disconnect cleanly so user can retry
                    _intentionalDisconnect = true;
                    _loginRejected = true;
                    if (_isReconnecting)
                    {
                        CancelPendingReconnect();
                        _loginAttemptTcs?.TrySetResult(false);
                        _network.Disconnect(raiseEvent: false);
                    }
                    else
                    {
                        _network.Disconnect(raiseEvent: true, reason: "Login rejected. Change username and try again.");
                    }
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
                    UserCount = members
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

        if (text.StartsWith('/'))
        {
            await HandleSlashCommandAsync(text);
            return;
        }

        if (!_isLoggedIn)
        {
            AppendErrorMessage("Connect to a server first.");
            return;
        }

        await _network.SendLineAsync(Protocol.Encode("MSG", text));
    }

    private async Task HandleSlashCommandAsync(string input)
    {
        int firstSpace = input.IndexOf(' ');
        string cmd = (firstSpace < 0 ? input : input[..firstSpace]).ToLowerInvariant();
        string args = firstSpace < 0 ? string.Empty : input[(firstSpace + 1)..].Trim();

        if (cmd == "/help")
        {
            ShowHelpMessage();
            return;
        }

        if (!_isLoggedIn)
        {
            AppendErrorMessage("Connect to a server first.");
            return;
        }

        switch (cmd)
        {
            case "/dm":
            {
                int spaceIdx = args.IndexOf(' ');
                if (spaceIdx <= 0 || spaceIdx >= args.Length - 1)
                {
                    AppendErrorMessage("Usage: /dm <username> <message>");
                    return;
                }
                string target = args[..spaceIdx].Trim();
                string body = args[(spaceIdx + 1)..].Trim();
                await _network.SendLineAsync(Protocol.Encode("DM", target, body));
                break;
            }
            case "/poll":
            {
                var parts = args.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
                if (parts.Count < 3)
                {
                    AppendErrorMessage("Usage: /poll <question>|<option1>|<option2>[|<option3>...]");
                    return;
                }
                var fields = new List<string> { "POLL_CREATE" };
                fields.AddRange(parts);
                await _network.SendLineAsync(Protocol.Encode(fields));
                break;
            }
            case "/vote":
            {
                string[] parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !int.TryParse(parts[0], out int pollId) || !int.TryParse(parts[1], out int optNum) || optNum < 1)
                {
                    AppendErrorMessage("Usage: /vote <pollId> <optionNumber (1-based)>");
                    return;
                }
                await _network.SendLineAsync(Protocol.Encode("POLL_VOTE", pollId.ToString(), (optNum - 1).ToString()));
                break;
            }
            case "/join":
            {
                if (string.IsNullOrEmpty(args))
                {
                    AppendErrorMessage("Usage: /join <room>");
                    return;
                }
                await _network.SendLineAsync(Protocol.Encode("JOIN_ROOM", args));
                break;
            }
            case "/create":
            {
                if (string.IsNullOrEmpty(args))
                {
                    AppendErrorMessage("Usage: /create <room>");
                    return;
                }
                await _network.SendLineAsync(Protocol.Encode("CREATE_ROOM", args));
                break;
            }
            case "/quit":
                await DisconnectUserAsync();
                break;
            default:
                AppendErrorMessage($"Unknown command '{cmd}'. Type /help to see available commands.");
                break;
        }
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

    private void SetReconnectingUiState(int attempt, int maxAttempts)
    {
        HostTextBox.IsEnabled = false;
        PortTextBox.IsEnabled = false;
        UsernameTextBox.IsEnabled = false;

        MessageInputBox.IsEnabled = false;
        SendButton.IsEnabled = false;
        NewRoomButton.IsEnabled = false;
        NewPollButton.IsEnabled = false;
        HeaderCreatePollButton.IsEnabled = false;

        StatusDot.Fill = (Brush)FindResource("AccentAmber");
        StatusText.Text = $"Reconnecting ({attempt}/{maxAttempts})...";
        ConnectButton.Content = "Cancel";
        ConnectButton.Style = (Style)FindResource("SecondaryButton");
        CurrentRoomTitle.Text = string.IsNullOrWhiteSpace(_lastRoom)
            ? "# reconnecting..."
            : $"# {_lastRoom} (reconnecting)";
        CurrentRoomSubtitle.Text = $"Attempt {attempt} of {maxAttempts} · {_lastHost}:{_lastPort}";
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
