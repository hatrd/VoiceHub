using System.Net.WebSockets;
using System.Text;
using Newtonsoft.Json;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Outputs;

public sealed class EchoLiveOutputPlugin : IOutputPlugin
{
    private const string ClientName = "VoiceHub";
    private readonly EchoLiveOptions _options;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly string _uuid = $"voicehub-{Guid.NewGuid():N}";
    private ClientWebSocket? _socket;
    private bool _disposed;

    public EchoLiveOutputPlugin(EchoLiveOptions options)
    {
        _options = options;
    }

    public string Id => "echo_live";
    public event EventHandler<OutputStatusUpdate>? StatusChanged;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled) return;
        try
        {
            await ConnectAsync(cancellationToken);
            RuntimeLog.Info("Echo-Live output plugin started.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RuntimeLog.Warn($"Echo-Live WebSocket is not available yet; it will reconnect when a subtitle is sent. {ex.Message}");
        }
    }

    public async Task<OutputSubmission> SubmitAsync(DispatchJob job, CancellationToken cancellationToken)
    {
        if (!_options.Enabled) throw new InvalidOperationException("Echo-Live output is disabled.");
        Publish(new OutputStatusUpdate(Id, job.Id, OutputStatus.Pending));
        try
        {
            await _sendGate.WaitAsync(cancellationToken);
            try
            {
                await ConnectCoreAsync(cancellationToken);
                var envelope = new
                {
                    action = "message_data",
                    target = (string?)null,
                    from = CreateSender(),
                    data = new
                    {
                        username = _options.Username,
                        messages = new[] { new { message = job.Text } },
                    },
                };
                await SendJsonAsync(envelope, cancellationToken);
            }
            finally
            {
                _sendGate.Release();
            }

            Publish(new OutputStatusUpdate(Id, job.Id, OutputStatus.Done, Timestamp: DateTimeOffset.UtcNow));
            RuntimeLog.Info($"Echo-Live subtitle sent. job={job.Id}");
            return new OutputSubmission(Id, job.Id);
        }
        catch (Exception ex)
        {
            Publish(new OutputStatusUpdate(Id, job.Id, OutputStatus.Failed, ex.Message, DateTimeOffset.UtcNow));
            throw;
        }
    }

    public Task CancelAsync(DispatchJob job, CancellationToken cancellationToken)
    {
        Publish(new OutputStatusUpdate(Id, job.Id, OutputStatus.Cancelled, Timestamp: DateTimeOffset.UtcNow));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _socket?.Abort();
        _socket?.Dispose();
        _sendGate.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await _sendGate.WaitAsync(cancellationToken);
        try
        {
            await ConnectCoreAsync(cancellationToken);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task ConnectCoreAsync(CancellationToken cancellationToken)
    {
        if (_socket?.State == WebSocketState.Open) return;
        _socket?.Abort();
        _socket?.Dispose();
        _socket = new ClientWebSocket();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.ConnectTimeoutSeconds, 1, 30)));
        await _socket.ConnectAsync(new Uri(_options.WebSocketUrl), timeout.Token);
        await SendJsonAsync(new
        {
            action = "hello",
            target = (string?)null,
            from = CreateSender(),
            data = new { hidden = false, targeted = false },
        }, timeout.Token);
    }

    private object CreateSender() => new
    {
        name = ClientName,
        uuid = _uuid,
        type = "client",
        timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    };

    private async Task SendJsonAsync(object value, CancellationToken cancellationToken)
    {
        if (_socket?.State != WebSocketState.Open) throw new InvalidOperationException("Echo-Live WebSocket is not connected.");
        var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value));
        await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
    }

    private void Publish(OutputStatusUpdate update)
    {
        try { StatusChanged?.Invoke(this, update); } catch (Exception ex) { RuntimeLog.Error("Echo-Live status handler failed.", ex); }
    }
}
