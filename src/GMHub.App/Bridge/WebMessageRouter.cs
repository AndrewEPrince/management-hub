using System.Text.Json;

namespace GMHub.App.Bridge;

/// <summary>
/// Thin JSON-RPC-style dispatcher for messages arriving from the WebView2 frontend
/// via window.chrome.webview.postMessage. One handler per bridge "method" name
/// (e.g. "roster.get", "sync.now") is registered here; feature areas add their own
/// handlers without touching the transport.
/// </summary>
public sealed class WebMessageRouter
{
    private readonly Dictionary<string, Func<JsonElement, Task<object?>>> _handlers = new();

    public void On(string method, Func<JsonElement, Task<object?>> handler) => _handlers[method] = handler;

    public async Task<BridgeResponse> DispatchAsync(string rawJson)
    {
        BridgeRequest request;
        try
        {
            request = JsonSerializer.Deserialize<BridgeRequest>(rawJson)
                      ?? throw new JsonException("empty request");
        }
        catch (JsonException ex)
        {
            return new BridgeResponse { Id = 0, Error = $"malformed request: {ex.Message}" };
        }

        if (!_handlers.TryGetValue(request.Method, out var handler))
        {
            return new BridgeResponse { Id = request.Id, Error = $"unknown method: {request.Method}" };
        }

        try
        {
            var result = await handler(request.Params).ConfigureAwait(true);
            return new BridgeResponse { Id = request.Id, Result = result };
        }
        catch (Exception ex)
        {
            return new BridgeResponse { Id = request.Id, Error = ex.Message };
        }
    }
}
