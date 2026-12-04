using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Documents;

public enum DocumentExtractor
{
    Local,
    DocumentIntelligence,
}

public sealed class DocumentOptions
{
    public const string Section = "Documents";

    /// <summary>The blob container that holds the documents.</summary>
    [Required]
    public string Container { get; set; } = "documents";

    [EnumDataType(typeof(DocumentExtractor))]
    public DocumentExtractor Extractor { get; set; }

    /// <summary>The address of Azure Document Intelligence, if that is the extractor.</summary>
    public Uri? Endpoint { get; set; }
}
