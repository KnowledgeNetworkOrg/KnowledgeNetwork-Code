namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Summary of class members
/// </summary>
public class ClassMemberSummary
{
    public int FieldCount { get; set; }

    public int PropertyCount { get; set; }

    /// <summary>
    /// Number of methods in the class (excluding constructors)
    /// </summary>
    public int MethodCount { get; set; }

    public int ConstructorCount { get; set; }

    public int NestedTypeCount { get; set; }

    public int EventCount { get; set; }

    public int IndexerCount { get; set; }

    public int OperatorCount { get; set; }
}