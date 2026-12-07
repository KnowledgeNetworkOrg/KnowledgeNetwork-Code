using System.Globalization;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>
/// One value a GraphQL query takes, as the pair of <c>gh</c> arguments that carry it.
/// </summary>
public sealed record GraphQlVariable
{
    private GraphQlVariable(string flag, string argument)
    {
        Flag = flag;
        Argument = argument;
    }

    /// <summary><c>-f</c> or <c>-F</c>.</summary>
    public string Flag { get; }

    /// <summary><c>name=value</c>.</summary>
    public string Argument { get; }

    public static GraphQlVariable Text(string name, string value) =>
        new("-f", $"{name}={value}");

    // -f keeps a value a string; -F lets gh infer the type, which is what makes $number an Int.
    public static GraphQlVariable Number(string name, int value) =>
        new("-F", $"{name}={value.ToString(CultureInfo.InvariantCulture)}");
}
