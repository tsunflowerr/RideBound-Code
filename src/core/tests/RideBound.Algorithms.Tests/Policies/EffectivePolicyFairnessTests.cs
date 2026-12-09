using RideBound.Algorithms.Candidates;
using RideBound.Algorithms.Commitments;
using RideBound.Algorithms.Policies;
using RideBound.Application.Commitments;
using RideBound.Application.Optimization;
using RideBound.Application.State;
using RideBound.Domain.Commitments;
using RideBound.Domain.Common;
using RideBound.Domain.Runs;
using RideBound.Domain.Validation;

namespace RideBound.Algorithms.Tests.Policies;

public sealed class EffectivePolicyFairnessTests
{
    private const string PolicyId = "uniform-v1";
    private const long DropEtaHardLimit = 30_000;

    private static readonly RidePoolingPolicyKind[] ExemptKinds = [];

    [Theory]
    [InlineData(RidePoolingPolicyKind.RideBoundHardVector)]
    public void A_commitment_arm_is_scored_against_the_configured_limits(
        RidePoolingPolicyKind kind)
    {
        var policy = EffectivePolicyFor(kind);

        Assert.Equal(
            Fingerprint(ConfiguredPolicy(DropEtaHardLimit)),
            Fingerprint(policy));
    }

    [Theory]
    [InlineData(RidePoolingPolicyKind.RideBoundHardVector)]
    public void A_commitment_arm_keeps_a_configured_deadline(RidePoolingPolicyKind kind)
    {
        var policy = EffectivePolicyFor(kind, deadlinePermille: 350);

        Assert.Equal(
            Fingerprint(ConfiguredPolicy(DropEtaHardLimit, 350)),
            Fingerprint(policy));
    }

    [Fact]
    public void Every_declared_policy_kind_is_classified_deliberately()
    {
        var exempted = SupportedKinds()
            .Where(kind => EffectivePolicyFor(kind).Limits.Values
                .All(limit => limit.HardLimit is null))
            .OrderBy(kind => (int)kind)
            .ToArray();

        Assert.Equal(ExemptKinds.OrderBy(kind => (int)kind), exempted);
    }

    private static string Fingerprint(CommitmentPolicy policy) =>
        string.Join(
            "|",
            new[]
            {
                policy.PolicyId,
                ((int)policy.FinalConfirmationLocks).ToString(),
                policy.DropEtaDeadlineSlackPermille?.ToString() ?? "none",
            }.Concat(
                CommitmentDimensionVocabulary.Ordered.Select(
                    dimension => string.Join(
                        ":",
                        (int)dimension,
                        policy.Limits[dimension].HardLimit?.ToString() ?? "none",
                        (int)policy.Limits[dimension].ApplicablePhases))));

    private static IEnumerable<RidePoolingPolicyKind> SupportedKinds() =>
        Enum.GetValues<RidePoolingPolicyKind>();

    private static CommitmentPolicy EffectivePolicyFor(
        RidePoolingPolicyKind kind,
        long? dropEtaHardLimit = DropEtaHardLimit,
        int? deadlinePermille = null)
    {
        var request = AlgorithmTestData.PendingRequest("request-1");
        var unadvanced = AlgorithmTestData.CreateState(
            [request],
            [AlgorithmTestData.Vehicle()]);
        var state = unadvanced with
        {
            Run = unadvanced.Run.AdvanceEpoch(
                1,
                unadvanced.Run.SimulationTime).Value!,
            NextEventSequence = 2,
        };
        var before = OnlineState.Create(
            RideBoundRun.Create(
                AlgorithmTestData.RunId,
                AlgorithmTestData.ScenarioId,
                new SimTime(0)),
            state.ExpectedInitialTravelTimeSnapshotHash);
        var configured = ConfiguredPolicy(
            dropEtaHardLimit,
            deadlinePermille);
        var solverBudget = DeterministicSolverBudget.Create(1000, 1000, 1).Value!;
        var executionBudget =
            DeterministicCandidateSelectionExecutionBudget.Create(
                100_000,
                100_000,
                solverBudget).Value!;
        var context = new CommitmentMechanismContext(
            before,
            state,
            new CommitmentPolicyCatalog([configured]),
            "effective-policy-fairness",
            1);
        var result = new SolverBackedRidePoolingPolicy(
            new NoIncumbentSolver()).Decide(
                context,
                new CandidateGenerationOptions(
                    maximumCandidatesPerVehicle: 100,
                    maximumNewRequestsPerVehicle: 1,
                    maximumExplorationWorkUnits: 100_000),
                new SolverBackedRidePoolingPolicyOptions(kind, executionBudget));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        Assert.True(
            context.Policies.TryGetPolicy(PolicyId, out var policy));
        return policy;
    }

    private static CommitmentPolicy ConfiguredPolicy(
        long? dropEtaHardLimit,
        int? deadlinePermille = null) =>
        new(
            PolicyId,
            CommitmentDimensionVocabulary.Ordered.Select(
                dimension => new CommitmentDimensionLimit(
                    dimension,
                    dimension == CommitmentDimension.DropEtaTotalMs
                        ? dropEtaHardLimit
                        : null,
                    dimension == CommitmentDimension.VehicleSwitchCount
                        ? CommitmentPhase.WaitingPickup
                        : CommitmentPhase.AllActive)),
            dropEtaDeadlineSlackPermille: deadlinePermille);

    private sealed class NoIncumbentSolver : ICandidateSelectionSolver
    {
        public CandidateSelectionSolveResult Solve(
            CandidateSelectionProblem problem,
            DeterministicSolverBudget budget) =>
            CandidateSelectionSolveResult.Unknown(
                CandidateSelectionSolverDiagnostics.Create(
                    problem,
                    budget,
                    0,
                    0,
                    []).Value!,
                "TEST_UNKNOWN",
                "The fairness test solver never produces an incumbent.");
    }
}
