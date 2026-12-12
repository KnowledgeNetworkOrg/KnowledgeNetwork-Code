using KnowledgeNetworkCode.Capabilities;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>One chat turn's key: the secret the turn's agent reaches the MCP server with.</summary>
/// <remarks>
/// It holds the calls the server answered for the chat's reply. The secret is never written or
/// logged, and the key stops working when the turn ends.
/// </remarks>
public sealed class OpenChatKey : IDisposable
{
    private readonly ChatKeys _keys;
    private readonly string _chatId;
    private readonly Action<McpCallMade> _record;
    private int _disposed;

    internal OpenChatKey(
        ChatKeys keys,
        string chatId,
        string secret,
        Caller caller,
        Action<McpCallMade> record)
    {
        _keys = keys;
        _chatId = chatId;
        Secret = secret;
        Caller = caller;
        _record = record;
    }

    public string Secret { get; }

    public Caller Caller { get; }

    /// <summary>Hands one answered call to the callback, and never fails the caller when that does.</summary>
    public void Record(McpCallMade call)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _record(call);
        }
        catch (Exception)
        {
            // A failed record must never fail the AI's call.
        }
    }

    /// <summary>Drops the key, so it answers 401 from here on. Calling it twice does nothing.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _keys.Dropped(_chatId, this);
    }

    /// <summary>A fixed text, so a key that reaches a view or a log carries no part of the secret.</summary>
    public override string ToString() => "open chat key";
}
