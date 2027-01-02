namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>Exactly which code a repository holds, with the changes nobody committed.</summary>
/// <param name="Id">The same for the same files with the same content, whatever is committed.</param>
/// <param name="Files">The fingerprint of each file, by repository-relative path.</param>
public sealed record CodeFingerprint(string Id, IReadOnlyDictionary<string, string> Files);
