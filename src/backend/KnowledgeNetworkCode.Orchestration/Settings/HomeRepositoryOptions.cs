namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// A single home repository at the root of the user file, read as a list of one when the computer
/// file lists none.
/// </summary>
public sealed class HomeRepositoryOptions
{
    public string? HomeRepository { get; set; }
}
