using System.Security.Cryptography;

namespace KnowledgeNetworkCode.Capabilities;

public sealed class HeldResults
{
    public const int Limit = 20_000;

    public const int PartLength = 9_000;

    public const int KeptPerCaller = 10;

    private readonly object gate = new();

    private readonly Dictionary<string, List<(string Handle, string Text)>> byCaller =
        new(StringComparer.Ordinal);

    public string Hold(string callerId, string text)
    {
        lock (gate)
        {
            if (!byCaller.TryGetValue(callerId, out var held))
            {
                held = [];
                byCaller[callerId] = held;
            }

            string handle;

            do
            {
                handle = $"held-{Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()}";
            }
            while (held.Exists(result => string.Equals(result.Handle, handle, StringComparison.Ordinal)));

            held.Add((handle, text));

            while (held.Count > KeptPerCaller)
            {
                held.RemoveAt(0);
            }

            return handle;
        }
    }

    public string? Find(string callerId, string handle)
    {
        lock (gate)
        {
            return byCaller.TryGetValue(callerId, out var held)
                ? held.Find(result => string.Equals(result.Handle, handle, StringComparison.Ordinal)).Text
                : null;
        }
    }

    public void ForgetCaller(string callerId)
    {
        lock (gate)
        {
            byCaller.Remove(callerId);
        }
    }
}
