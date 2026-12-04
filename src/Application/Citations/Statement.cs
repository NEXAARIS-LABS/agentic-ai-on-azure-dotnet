using System.Text.Json.Serialization;

namespace AgenticAi.Application.Citations;

[JsonConverter(typeof(JsonStringEnumConverter<Support>))]
public enum Support
{
    /// <summary>The documents don't answer the question, so there is nothing to support.</summary>
    NotNeeded,

    /// <summary>The check could not be completed.</summary>
    NotChecked,

    /// <summary>No text in the documents was found that supports the statement.</summary>
    Missing,

    /// <summary>The quote is in the source. That does not prove that the statement follows from it.</summary>
    QuoteVerified,
}

/// <summary>Part of a reply. The statements of a reply join back into its exact text.</summary>
/// <param name="Source">The number of the source that holds the quote.</param>
public sealed record Statement(string Text, Support Support, int? Source = null, string? Quote = null);
