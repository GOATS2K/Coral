namespace Coral.Inference;

/// <summary>A track could not be analysed: it could not be decoded, or it is too short.</summary>
public class EmbeddingException(string message) : Exception(message);
