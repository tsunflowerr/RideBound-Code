using RideBound.Application.Commitments;
using RideBound.Application.State;
using RideBound.Domain.Validation;

namespace RideBound.Algorithms.Commitments;

public sealed record CommitmentMechanismContext(
    OnlineState BeforeEventState,
    OnlineState ReducedState,
    ICommitmentPolicyProvider Policies,
    string PublicationScope,
    long SourceEventSequence);

public sealed record CommitmentAssessmentWitness(
    string Code,
    string Message);
