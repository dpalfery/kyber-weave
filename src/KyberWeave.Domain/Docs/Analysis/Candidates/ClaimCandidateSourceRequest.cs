using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Docs.Graph;

namespace KyberWeave.Core.Docs.Analysis.Candidates;

/// <summary>Immutable input shared by candidate-source implementations.</summary>
public sealed record ClaimCandidateSourceRequest(
    IReadOnlyList<Claim> Claims,
    DocGraphProjection Graph,
    DocsAnalysisSearchConfig Search);
