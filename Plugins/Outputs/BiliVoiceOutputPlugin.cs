using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using Newtonsoft.Json.Linq;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.Plugins.Outputs;

public sealed class BiliVoiceOutputPlugin : IOutputPlugin
{
    private readonly BiliVoiceOptions _options;
    private readonly HttpClient _httpClient;
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _receiveCts;
    private Task? _receiveTask;
    private bool _disposed;

    public BiliVoiceOutputPlugin(BiliVoiceOptions options)
    {
        _options = options;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(Math.Clamp(options.ConnectTimeoutSeconds, 1, 30)),
        };
    }

    public string Id => "bili_voice";
    public event EventHandler<OutputStatusUpdate>? StatusChanged;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled || _receiveTask is not null) return Task.CompletedTask;
        ValidateRoomRouting();
        _receiveCts = new CancellationTokenSource();
        _receiveTask = Task.Run(() => MaintainStatusSocketAsync(_receiveCts.Token));
        RuntimeLog.Info("BiliVoice output plugin started; status connection is supervised in the background.");
        return Task.CompletedTask;
    }

    public async Task<OutputSubmission> SubmitAsync(DispatchJob job, CancellationToken cancellationToken)
    {
        if (!_options.Enabled) throw new InvalidOperationException("BiliVoice output is disabled.");
        ValidateRoomRouting();
        if (string.IsNullOrWhiteSpace(_options.EnqueueUrl)) throw new InvalidOperationException("BiliVoice enqueue URL is empty.");
        if (_socket?.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("BiliVoice status WebSocket is not connected; the task was not enqueued.");
        }

        using var response = await _httpClient.PostAsJsonAsync(
            _options.EnqueueUrl,
            new
            {
                text = job.Text,
                priority = _options.Priority,
                room_id = _options.RoomId,
            },
            cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"BiliVoice enqueue failed: {(int)response.StatusCode} {payload}");
        }

        var json = JObject.Parse(payload);
        if (!json.Value<bool?>("ok").GetValueOrDefault())
        {
            throw new InvalidOperationException($"BiliVoice rejected the task: {payload}");
        }

        var key = json["data"]?["key"]?.ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("BiliVoice response did not contain a task key.");
        }

        PublishStatus(new OutputStatusUpdate(Id, key, OutputStatus.Pending));
        RuntimeLog.Info($"BiliVoice task enqueued. job={job.Id}, key={key}");
        return new OutputSubmission(Id, key);
    }

    public Task CancelAsync(DispatchJob job, CancellationToken cancellationToken)
    {
        RuntimeLog.Warn($"BiliVoice has no external cancel endpoint; job={job.Id} was only cancelled locally.");
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _receiveCts?.Cancel();
        _socket?.Abort();
        if (_receiveTask is not null)
        {
            try { await _receiveTask; } catch { }
        }
        _socket?.Abort();
        _socket?.Dispose();
        _receiveCts?.Dispose();
        _httpClient.Dispose();
    }

    private async Task MaintainStatusSocketAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.StatusWebSocketUrl))
        {
            RuntimeLog.Warn("BiliVoice status WebSocket URL is empty; status tracking is unavailable.");
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            ClientWebSocket? socket = null;
            try
            {
                socket = new ClientWebSocket();
                _socket = socket;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(_options.ConnectTimeoutSeconds));
                await socket.ConnectAsync(new Uri(_options.StatusWebSocketUrl), timeout.Token);
                RuntimeLog.Info("BiliVoice status WebSocket connected.");
                await ReceiveStatusLoopAsync(socket, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                {
                    RuntimeLog.Warn("BiliVoice status WebSocket closed; reconnecting.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.Warn($"BiliVoice status WebSocket unavailable: {ex.Message} Retrying in {_options.ReconnectDelaySeconds}s.");
            }
            finally
            {
                if (ReferenceEquals(_socket, socket)) _socket = null;
                socket?.Abort();
                socket?.Dispose();
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.ReconnectDelaySeconds), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task ReceiveStatusLoopAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close) return;
                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            HandleStatusPayload(Encoding.UTF8.GetString(message.ToArray()));
        }
    }

    private void HandleStatusPayload(string payload)
    {
        try
        {
            var json = JObject.Parse(payload);
            var type = json["type"]?.ToString();
            if (!string.Equals(type, "TTS_STATUS", StringComparison.OrdinalIgnoreCase)) return;
            var key = json["tts_key"]?.ToString() ?? json["key"]?.ToString();
            var status = json["status"]?.ToString()?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(status)) return;
            var mapped = status switch
            {
                "pending" => OutputStatus.Pending,
                "playing" => OutputStatus.Playing,
                "done" => OutputStatus.Done,
                "cancelled" => OutputStatus.Cancelled,
                "failed" => OutputStatus.Failed,
                _ => (OutputStatus?)null,
            };
            if (mapped is not null)
            {
                PublishStatus(new OutputStatusUpdate(Id, key, mapped.Value, json["error"]?.ToString(), DateTimeOffset.UtcNow));
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Warn($"Invalid BiliVoice status payload: {ex.Message}");
        }
    }

    private void PublishStatus(OutputStatusUpdate update)
    {
        try { StatusChanged?.Invoke(this, update); } catch (Exception ex) { RuntimeLog.Error("BiliVoice status handler failed.", ex); }
    }

    private void ValidateRoomRouting()
    {
        if (_options.RoomId <= 0)
        {
            throw new InvalidOperationException("BiliVoice requires a real Bilibili live room number.");
        }
        if (!BiliVoiceRoomRouting.MatchesStatusChannel(_options.StatusWebSocketUrl, _options.RoomId))
        {
            throw new InvalidOperationException("BiliVoice HTTP room_id and status WebSocket room_id must match.");
        }
    }
}
