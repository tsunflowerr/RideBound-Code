using RideBound.Algorithms.Candidates;
using RideBound.Algorithms.Commitments;

namespace RideBound.Algorithms.Policies;

public static class PolicyDecisionSteps
{
    internal static DispatchDecisionResult Finish(
        CommitmentMechanismContext context,
        IReadOnlyList<VehicleCandidateSet> candidates,
        FleetSelectionResult selected)
    {
        if (!selected.IsSuccess)
        {
            return DispatchDecisionResult.Failure(selected.Witness!);
        }

        return SelectionApplier.ApplySelection(
            context.ReducedState,
            selected.Selection!,
            candidates);
    }

    internal static DispatchDecisionResult GenerationFailure(
        CandidateGenerationWitness witness) =>
        DispatchDecisionResult.Failure(
            new DecisionWitness(
                DecisionFailureCodes.CandidateGenerationFailed,
                witness.Message));
}
