namespace KyberWeave.Core.Docs.Analysis.Candidates;

/// <summary>Infrastructure-neutral port for bounded claim candidate generation.</summary>
public interface IClaimCandidateSource
{
    CandidateSourceKind Kind { get; }

    ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request);
}
