using System.IO;
using System.Net.Sockets;
using System.Text;

namespace TcpChatClient.Networking;

/// <summary>
/// Raw TCP socket client using TcpClient / NetworkStream and StreamReader for proper
/// newline-delimited message framing over TCP streams.
/// </summary>
public sealed class ChatNetworkClient : IDisposable
{
    public const int DefaultHeartbeatIntervalMs = 15_000;
    public const int DefaultPongTimeoutMs = 10_000;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private TcpClient? _tcpClient;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disconnectedRaised;
    private long _lastReceivedTickMs;
    private volatile bool _disposed;

    public int HeartbeatIntervalMs { get; set; } = DefaultHeartbeatIntervalMs;
    public int PongTimeoutMs { get; set; } = DefaultPongTimeoutMs;

    public bool IsConnected => !_disposed && _tcpClient?.Connected == true && _cts is { IsCancellationRequested: false };

    public event Action<string>? LineReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(string host, int port, int timeoutMs = 5000, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Disconnect(raiseEvent: false);

        var tcpClient = new TcpClient { NoDelay = true };
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(timeoutMs);
        try
        {
            await tcpClient.ConnectAsync(host, port, connectCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            tcpClient.Dispose();
            throw new TimeoutException($"Connection timed out after {timeoutMs} ms ({host}:{port}).");
        }
        catch
        {
            tcpClient.Dispose();
            throw;
        }

        var stream = tcpClient.GetStream();
        var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { NewLine = "\n" };
        var cts = new CancellationTokenSource();

        _tcpClient = tcpClient;
        _reader = reader;
        _writer = writer;
        _cts = cts;
        Interlocked.Exchange(ref _disconnectedRaised, 0);
        Interlocked.Exchange(ref _lastReceivedTickMs, Environment.TickCount64);

        _ = Task.Run(() => ReceiveLoopAsync(reader, cts.Token));
        _ = Task.Run(() => HeartbeatLoopAsync(cts.Token));
    }

    public async Task SendLineAsync(string line)
    {
        if (_disposed || _writer is null || !IsConnected)
            return;

        bool lockAcquired = false;
        try
        {
            await _writeLock.WaitAsync();
            lockAcquired = true;

            if (_disposed || _writer is null || !IsConnected)
                return;

            await _writer.WriteLineAsync(line);
            await _writer.FlushAsync();
        }
        catch (ObjectDisposedException)
        {
            // Client disposed while sending
        }
        catch (Exception ex)
        {
            Disconnect(raiseEvent: true, reason: $"Send failed: {ex.Message}");
        }
        finally
        {
            if (lockAcquired)
            {
                try { _writeLock.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }
        }
    }

    public void Disconnect(bool raiseEvent = true, string reason = "Disconnected.")
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        var writer = Interlocked.Exchange(ref _writer, null);
        var reader = Interlocked.Exchange(ref _reader, null);
        var tcp = Interlocked.Exchange(ref _tcpClient, null);

        try { writer?.Dispose(); } catch { /* ignore */ }
        try { reader?.Dispose(); } catch { /* ignore */ }
        try { tcp?.Dispose(); } catch { /* ignore */ }

        if (raiseEvent && Interlocked.Exchange(ref _disconnectedRaised, 1) == 0)
        {
            Disconnected?.Invoke(reason);
        }
    }

    private async Task ReceiveLoopAsync(StreamReader reader, CancellationToken token)
    {
        string reason = "Server closed the connection.";
        try
        {
            while (!token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(token);
                if (line is null)
                    break;

                Interlocked.Exchange(ref _lastReceivedTickMs, Environment.TickCount64);

                if (line.Length == 0)
                    continue;

                if (IsControlCommand(line, "PING"))
                {
                    _ = SendLineAsync("PONG");
                    continue;
                }

                if (IsControlCommand(line, "PONG"))
                {
                    continue;
                }

                LineReceived?.Invoke(line);
            }
        }
        catch (OperationCanceledException)
        {
            reason = "Disconnected by user.";
        }
        catch (IOException ex)
        {
            reason = $"Connection lost: {ex.Message}";
        }
        catch (ObjectDisposedException)
        {
            reason = "Connection closed.";
        }
        catch (Exception ex)
        {
            reason = $"Receive error: {ex.Message}";
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                Disconnect(raiseEvent: true, reason: reason);
            }
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                int intervalMs = Math.Max(1_000, HeartbeatIntervalMs);
                int pongTimeoutMs = Math.Max(1_000, PongTimeoutMs);

                long now = Environment.TickCount64;
                long lastReceived = Interlocked.Read(ref _lastReceivedTickMs);
                long elapsed = now - lastReceived;

                if (elapsed < intervalMs)
                {
                    int waitMs = (int)Math.Max(50, intervalMs - elapsed);
                    await Task.Delay(waitMs, token);
                    continue;
                }

                long pingSentAt = Environment.TickCount64;
                Task sendTask = SendLineAsync("PING");

                using (var sendTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    Task sendTimeoutTask = Task.Delay(pongTimeoutMs, sendTimeoutCts.Token);
                    Task completed = await Task.WhenAny(sendTask, sendTimeoutTask);
                    if (completed == sendTimeoutTask)
                    {
                        if (!token.IsCancellationRequested)
                        {
                            Disconnect(raiseEvent: true, reason: "Connection lost (heartbeat timeout).");
                        }
                        break;
                    }
                    sendTimeoutCts.Cancel();
                }

                await sendTask;
                if (token.IsCancellationRequested)
                    break;

                long remainingMs = pongTimeoutMs - (Environment.TickCount64 - pingSentAt);
                if (remainingMs > 0)
                {
                    await Task.Delay((int)remainingMs, token);
                }

                if (!token.IsCancellationRequested && Interlocked.Read(ref _lastReceivedTickMs) < pingSentAt)
                {
                    Disconnect(raiseEvent: true, reason: "Connection lost (heartbeat timeout).");
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal cancellation on disconnect
        }
        catch (ObjectDisposedException)
        {
            // CTS disposed during disconnect
        }
    }

    private static bool IsControlCommand(string line, string command)
    {
        if (line.Equals(command, StringComparison.OrdinalIgnoreCase))
            return true;

        return line.Length > command.Length
            && line.StartsWith(command, StringComparison.OrdinalIgnoreCase)
            && line[command.Length] == '|';
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Disconnect(raiseEvent: false);
        _writeLock.Dispose();
    }
}
