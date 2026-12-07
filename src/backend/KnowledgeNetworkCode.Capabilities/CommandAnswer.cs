using System.Text.Json;
using System.Text.Json.Serialization;

namespace KnowledgeNetworkCode.Capabilities;

public sealed class CommandAnswer
{
    private static readonly JsonSerializerOptions Written = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private CommandAnswer(object? facts, CommandRefusal? refusal)
    {
        Facts = facts;
        Refusal = refusal;
    }

    public object? Facts { get; }

    public CommandRefusal? Refusal { get; }

    public static CommandAnswer Of(object facts) => new(facts, null);

    public static CommandAnswer Refused(RefusalKind kind, string sentence) =>
        new(null, new CommandRefusal(kind, sentence));

    public string Json() => Refusal is not null
        ? JsonSerializer.Serialize(new { refused = Refusal }, Written)
        : JsonSerializer.Serialize(new { facts = Facts }, Written);
}
