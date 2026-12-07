using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>
/// The outside AI applications the person made a secret for, held in memory behind a lock and kept
/// on disk in <c>mcp-callers.json</c> as a fingerprint of each secret.
/// </summary>
/// <remarks>
/// The file is the tool's own rather than a table in the runs database, because a runs database is
/// wiped when its layout changes and that would take every secret with it.
/// </remarks>
public sealed class McpCallers
{
    private const int Version = 1;

    private const int NameLimit = 60;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly DataFolder _data;
    private readonly TimeProvider _time;
    private readonly ILogger<McpCallers> _logger;
    private readonly object _gate = new();
    private readonly List<McpCaller> _callers = [];

    public McpCallers(DataFolder data, TimeProvider time, ILogger<McpCallers> logger)
    {
        _data = data;
        _time = time;
        _logger = logger;

        Load();
    }

    /// <summary>Every caller, oldest first by <see cref="McpCaller.MadeAt"/>.</summary>
    public IReadOnlyList<McpCaller> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _callers.OrderBy(caller => caller.MadeAt)];
            }
        }
    }

    /// <summary>Null when a caller may be made with this name, otherwise one sentence saying why not.</summary>
    public string? WhyRefused(string? name)
    {
        lock (_gate)
        {
            return WhyRefusedLocked(name);
        }
    }

    public MadeMcpCaller Make(string name)
    {
        var trimmed = name.Trim();
        var secret = $"knc_{Hex(RandomNumberGenerator.GetBytes(32))}";
        var caller = new McpCaller(
            Hex(RandomNumberGenerator.GetBytes(6)),
            trimmed,
            FingerprintOf(secret),
            _time.GetUtcNow());

        lock (_gate)
        {
            if (WhyRefusedLocked(trimmed) is { } refusal)
            {
                throw new ArgumentException(refusal);
            }

            _callers.Add(caller);

            try
            {
                WriteLocked();
            }
            catch
            {
                _callers.Remove(caller);
                throw;
            }
        }

        return new MadeMcpCaller(caller, secret);
    }

    /// <summary>Removes the caller with this id, and answers whether there was one.</summary>
    public bool Withdraw(string id)
    {
        lock (_gate)
        {
            var at = _callers.FindIndex(caller => string.Equals(caller.Id, id, StringComparison.Ordinal));

            if (at < 0)
            {
                return false;
            }

            var withdrawn = _callers[at];
            _callers.RemoveAt(at);

            try
            {
                WriteLocked();
            }
            catch
            {
                _callers.Insert(at, withdrawn);
                throw;
            }

            return true;
        }
    }

    /// <summary>The caller whose fingerprint is this secret's, or null when no caller has it.</summary>
    public McpCaller? Find(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return null;
        }

        var fingerprint = FingerprintOf(secret);

        lock (_gate)
        {
            return _callers.FirstOrDefault(caller =>
                string.Equals(caller.Fingerprint, fingerprint, StringComparison.Ordinal));
        }
    }

    private string? WhyRefusedLocked(string? name)
    {
        var trimmed = name?.Trim() ?? "";

        if (trimmed.Length == 0)
        {
            return "A name is needed, so you can tell your AI applications apart.";
        }

        if (trimmed.Length > NameLimit)
        {
            return $"A name is at most {NameLimit} characters.";
        }

        return _callers.Any(caller => string.Equals(caller.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ? $"There is already an AI application called '{trimmed}'."
            : null;
    }

    private static string FingerprintOf(string secret) => Hex(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private void WriteLocked()
    {
        Directory.CreateDirectory(_data.Path);

        var temporary = _data.McpCallers + ".writing";

        try
        {
            File.WriteAllText(
                temporary,
                JsonSerializer.Serialize(new CallersFile(Version, [.. _callers]), Format));
            File.Move(temporary, _data.McpCallers, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // The next write replaces it; failing to remove it must not hide why the write failed.
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_data.McpCallers))
            {
                return;
            }

            var stored = JsonSerializer.Deserialize<CallersFile>(
                File.ReadAllText(_data.McpCallers), Format);

            if (stored?.Callers is null)
            {
                _logger.LogWarning(
                    "The AI application secrets at {Path} could not be read, so none are held.",
                    _data.McpCallers);
                _callers.Clear();
                return;
            }

            if (stored.Version != Version)
            {
                _logger.LogWarning(
                    "The AI application secrets at {Path} are of another version, so none are held.",
                    _data.McpCallers);
                _callers.Clear();
                return;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var fingerprints = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var caller in stored.Callers)
            {
                if (caller is null
                    || string.IsNullOrWhiteSpace(caller.Id)
                    || string.IsNullOrWhiteSpace(caller.Name)
                    || string.IsNullOrWhiteSpace(caller.Fingerprint))
                {
                    _logger.LogWarning(
                        "An entry in {Path} has no id, name or fingerprint, so it is skipped.",
                        _data.McpCallers);
                    continue;
                }

                if (!ids.Add(caller.Id)
                    || !fingerprints.Add(caller.Fingerprint)
                    || !names.Add(caller.Name))
                {
                    _logger.LogWarning(
                        "An entry in {Path} repeats an id, fingerprint or name, so it is skipped.",
                        _data.McpCallers);
                    continue;
                }

                _callers.Add(caller);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            _callers.Clear();
            _logger.LogWarning(ex, "The AI application secrets at {Path} could not be read.", _data.McpCallers);
        }
    }

    private sealed record CallersFile(int Version, List<McpCaller> Callers);
}
