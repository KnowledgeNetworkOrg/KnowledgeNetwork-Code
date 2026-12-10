using System.Globalization;

namespace KnowledgeNetworkCode.Capabilities;

public sealed class MoreOfAHeldResult(HeldResults held) : ICommand
{
    public CommandDescription Description { get; } = new(
        "more_of_a_held_result",
        "Gives one part of an answer the tool held because it was too long. A held answer arrives as a receipt with held true, a handle, its size and its first part. Ask for the next part with the handle and the place it starts (the previous part's next). Join the parts in order and read the whole as JSON.",
        CommandGroup.Read,
        [
            new CommandInput("handle", "The handle the receipt gave.", true),
            new CommandInput(
                "from",
                "Where the part starts, as a whole number of characters from the start of the answer. Use the next the previous part gave. Leave it out for the first part.",
                false),
        ]);

    public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var handle = call.Inputs["handle"];
        var text = held.Find(call.Caller.Id, handle);

        if (text is null)
        {
            return Task.FromResult(CommandAnswer.Refused(
                RefusalKind.NoSuchThing,
                $"There is no held result called '{handle}' for you, because held results are lost when the tool restarts and the oldest are dropped to make room; ask the question again."));
        }

        var from = 0;

        if (call.Inputs.TryGetValue("from", out var fromText)
            && (!int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out from)
                || from >= text.Length))
        {
            return Task.FromResult(CommandAnswer.Refused(
                RefusalKind.WrongInput,
                $"The input 'from' must be a whole number from 0 to {text.Length - 1}."));
        }

        return Task.FromResult(CommandAnswer.Of(HeldPart.Of(handle, text, from)));
    }
}
