namespace KnowledgeNetworkCode.Capabilities;

public interface ICommand
{
    CommandDescription Description { get; }

    Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken);
}
