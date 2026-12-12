using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Capabilities;

public sealed class CommandCatalogue
{
    private static readonly Regex NamePattern = new(@"^[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, ICommand> commands;

    private readonly ILogger<CommandCatalogue> logger;

    private readonly HeldResults held;

    public CommandCatalogue(
        IEnumerable<ICommand> commands,
        ILogger<CommandCatalogue> logger,
        HeldResults held)
    {
        this.commands = new Dictionary<string, ICommand>(StringComparer.Ordinal);

        foreach (var command in commands)
        {
            var name = command.Description.Name;

            if (!NamePattern.IsMatch(name))
            {
                throw new ArgumentException(
                    $"A command's name is lowercase ASCII letters, digits and underscores, starting with a letter: '{name}'.",
                    nameof(commands));
            }

            if (!this.commands.TryAdd(name, command))
            {
                throw new ArgumentException($"Two commands are called '{name}'.", nameof(commands));
            }
        }

        this.logger = logger;
        this.held = held;
        Commands = [.. this.commands.Values
            .Select(command => command.Description)
            .OrderBy(description => description.Name, StringComparer.Ordinal)];
    }

    public IReadOnlyList<CommandDescription> Commands { get; }

    public async Task<CommandAnswer> RunAsync(
        string name,
        IReadOnlyDictionary<string, string> inputs,
        Caller caller,
        CancellationToken cancellationToken)
    {
        if (!commands.TryGetValue(name, out var command))
        {
            return CommandAnswer.Refused(RefusalKind.NoSuchThing, $"There is no command called '{name}'.");
        }

        if (!command.Description.IsOfferedTo(caller))
        {
            return CommandAnswer.Refused(RefusalKind.NoSuchThing, $"There is no command called '{name}'.");
        }

        var described = command.Description.Inputs;
        var known = described.Select(input => input.Name).ToHashSet(StringComparer.Ordinal);

        var unknown = inputs.Keys.FirstOrDefault(input => !known.Contains(input));

        if (unknown is not null)
        {
            return CommandAnswer.Refused(
                RefusalKind.WrongInput, $"The input '{unknown}' is not one this command takes.");
        }

        foreach (var input in described.Where(input => input.Required))
        {
            if (!inputs.TryGetValue(input.Name, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return CommandAnswer.Refused(
                    RefusalKind.WrongInput, $"The input '{input.Name}' is required.");
            }
        }

        try
        {
            return HeldIfTooLong(await command.RunAsync(new CommandCall(caller, inputs), cancellationToken), caller);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Command '{Command}' failed for caller '{Caller}'.",
                name,
                caller.Id);

            return CommandAnswer.Refused(RefusalKind.Failed, "The tool went wrong while answering.");
        }
    }

    private CommandAnswer HeldIfTooLong(CommandAnswer answer, Caller caller)
    {
        if (answer.Refusal is not null)
        {
            return answer;
        }

        var text = answer.Json();

        if (text.Length <= HeldResults.Limit)
        {
            return answer;
        }

        var handle = held.Hold(caller.Id, text);

        return CommandAnswer.Of(HeldPart.Of(handle, text, 0));
    }
}
