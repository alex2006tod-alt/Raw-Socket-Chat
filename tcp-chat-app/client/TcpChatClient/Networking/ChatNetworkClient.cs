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
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private TcpClient? _tcpClient;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disconnectedRaised;

    public bool IsConnected => _tcpClient?.Connected == true && _cts is { IsCancellationRequested: false };

    public event Action<string>? LineReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(string host, int port, int timeoutMs = 5000)
    {
        Disconnect(raiseEvent: false);

        var tcpClient = new TcpClient { NoDelay = true };
        using var connectCts = new CancellationTokenSource(timeoutMs);
        try
        {
            await tcpClient.ConnectAsync(host, port, connectCts.Token);
        }
        catch (OperationCanceledException)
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
        _tcpClient = tcpClient;
        _reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        _writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { NewLine = "\n" };
        _cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _disconnectedRaised, 0);

        _ = Task.Run(() => ReceiveLoopAsync(_reader, _cts.Token));
    }

    public async Task SendLineAsync(string line)
    {
        var writer = _writer;
        if (writer is null || !IsConnected)
            return;

        await _writeLock.WaitAsync();
        try
        {
            if (_writer is null || !IsConnected)
                return;

            await _writer.WriteLineAsync(line);
            await _writer.FlushAsync();
        }
        catch (Exception ex)
        {
            Disconnect(raiseEvent: true, reason: $"Send failed: {ex.Message}");
        }
        finally
        {
            _writeLock.Release();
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
        try { tcp?.Close(); tcp?.Dispose(); } catch { /* ignore */ }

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

                if (line.Length > 0)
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

    public void Dispose()
    {
        Disconnect(raiseEvent: false);
        _writeLock.Dispose();
    }
}
