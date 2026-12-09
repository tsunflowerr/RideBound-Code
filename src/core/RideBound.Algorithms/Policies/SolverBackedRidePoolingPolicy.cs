using RideBound.Algorithms.Candidates;
using RideBound.Algorithms.Commitments;
using RideBound.Application.Commitments;
using RideBound.Application.Optimization;
using RideBound.Domain.Common;
using RideBound.Domain.Validation;

namespace RideBound.Algorithms.Policies;

public enum RidePoolingPolicyKind
{
    RideBoundHardVector,
}

public static class RidePoolingPolicyRegistry
{
    public const string RideBoundHardVector = "ridebound-hard-vector";

    public static bool TryParse(
        string? policyId,
        out RidePoolingPolicyKind policyKind)
    {
        policyKind = policyId switch
        {
            RideBoundHardVector => RidePoolingPolicyKind.RideBoundHardVector,
            _ => default,
        };
        return policyId is RideBoundHardVector;
    }
}

public sealed record SolverBackedRidePoolingPolicyOptions
{
    public SolverBackedRidePoolingPolicyOptions(
        RidePoolingPolicyKind policyKind,
        DeterministicCandidateSelectionExecutionBudget executionBudget)
    {
        ArgumentNullException.ThrowIfNull(executionBudget);

        if (!Enum.IsDefined(policyKind))
        {
            throw new ArgumentOutOfRangeException(nameof(policyKind));
        }

        PolicyKind = policyKind;
        ExecutionBudget = executionBudget;
    }

    public RidePoolingPolicyKind PolicyKind { get; }

    public DeterministicCandidateSelectionExecutionBudget ExecutionBudget { get; }
}

public sealed class SolverBackedRidePoolingPolicy
{
    private readonly InsertionCandidateGenerator _generator;
    private readonly HardVectorCandidateAssessor _hardAssessor;
    private readonly SolverBackedFleetSelector _selector;
    private readonly CommitmentDecisionValidator _commitmentValidator;
    private readonly PhysicalPlanValidator _physicalValidator;

    public SolverBackedRidePoolingPolicy(
        ICandidateSelectionSolver solver,
        CommitmentDecisionValidator? commitmentValidator = null)
    {
        ArgumentNullException.ThrowIfNull(solver);
        _generator = new InsertionCandidateGenerator();
        _hardAssessor = new HardVectorCandidateAssessor();
        _selector = new SolverBackedFleetSelector(solver);
        _commitmentValidator = commitmentValidator
            ?? new CommitmentDecisionValidator();
        _physicalValidator = new PhysicalPlanValidator();
    }

    public DispatchDecisionResult Decide(
        CommitmentMechanismContext context,
        CandidateGenerationOptions generationOptions,
        SolverBackedRidePoolingPolicyOptions policyOptions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(generationOptions);
        ArgumentNullException.ThrowIfNull(policyOptions);

        var generated = _generator.Generate(
            context.ReducedState,
            generationOptions);

        if (!generated.IsSuccess)
        {
            return PolicyDecisionSteps.GenerationFailure(generated.Witness!);
        }

        var assessed = _hardAssessor.AssessAndFilter(
            context,
            generated.VehicleCandidates!);

        if (!assessed.IsSuccess)
        {
            return AssessmentFailure(assessed.Witness!);
        }

        var candidates = assessed.Batch!.FeasibleCandidateSets;
        var validationWorkUnits = CountCandidates(generated.VehicleCandidates!);
        var accounting = CreateAccounting(
            generated.Diagnostics!,
            validationWorkUnits,
            policyOptions.ExecutionBudget);

        if (!accounting.IsSuccess)
        {
            return DispatchDecisionResult.Failure(
                new DecisionWitness(
                    accounting.Failure!.Code,
                    accounting.Failure.Message));
        }

        var validator = new FullFleetValidator(
            context,
            candidates,
            _commitmentValidator,
            _physicalValidator);
        var selected = _selector.Select(
            candidates,
            policyOptions.ExecutionBudget,
            accounting.Value!,
            validator,
            assessed.Batch.Assessments);

        if (!selected.IsSuccess)
        {
            return DispatchDecisionResult.Failure(selected.Witness!);
        }

        var finished = PolicyDecisionSteps.Finish(
            context,
            candidates,
            FleetSelectionResult.Success(selected.Selection!.Selection));

        if (!finished.IsSuccess)
        {
            return finished;
        }

        return DispatchDecisionResult.Success(
            finished.Decision! with
            {
                SelectionExecution = selected.Selection.Execution,
                GenerationDiagnostics = generated.Diagnostics,
            });
    }

    private static DomainResult<CandidateSelectionPreSolveAccounting>
        CreateAccounting(
            CandidateGenerationDiagnostics diagnostics,
            long validationWorkUnits,
            DeterministicCandidateSelectionExecutionBudget budget)
    {
        // G2 work (null losses when off) is charged to the same generation budget.
        var generationWork = SaturatingSum(
            diagnostics.VehicleLosses
                .Select(value => value.ExplorationWorkUnits)
                .Concat((diagnostics.RelocationLosses ?? []).Select(value => value.WorkUnits)));
        return CandidateSelectionPreSolveAccounting.Create(
            budget,
            generationWork,
            validationWorkUnits);
    }

    private static long CountCandidates(
        IReadOnlyList<VehicleCandidateSet> candidates) =>
        SaturatingSum(candidates.Select(value => (long)value.Candidates.Count));

    private static long SaturatingSum(IEnumerable<long> values)
    {
        var sum = 0L;

        foreach (var value in values)
        {
            if (value > DomainLimits.MaxCanonicalInteger - sum)
            {
                return DomainLimits.MaxCanonicalInteger;
            }

            sum += value;
        }

        return sum;
    }

    private static DispatchDecisionResult AssessmentFailure(
        CommitmentAssessmentWitness witness) =>
        DispatchDecisionResult.Failure(
            new DecisionWitness(
                DecisionFailureCodes.CommitmentAssessmentFailed,
                witness.Message));

    private sealed class FullFleetValidator(
        CommitmentMechanismContext context,
        IReadOnlyList<VehicleCandidateSet> candidates,
        CommitmentDecisionValidator commitmentValidator,
        PhysicalPlanValidator physicalValidator) : IFleetSelectionValidator
    {
        public CandidateSelectionValidationResult Validate(FleetSelection selection)
        {
            var physicalFailure = SelectionApplier.ValidateSelection(
                context.ReducedState,
                selection,
                physicalValidator);

            if (physicalFailure is not null)
            {
                return CandidateSelectionValidationResult.Invalid(
                    physicalFailure.Code,
                    physicalFailure.Message);
            }

            var applied = SelectionApplier.ApplySelection(
                context.ReducedState,
                selection,
                candidates);

            if (!applied.IsSuccess)
            {
                return CandidateSelectionValidationResult.Invalid(
                    applied.Witness!.Code,
                    applied.Witness.Message);
            }

            var validated = commitmentValidator.Validate(
                new CommitmentValidationContext(
                    context.BeforeEventState,
                    context.ReducedState,
                    applied.Decision!.ProposedState,
                    context.Policies,
                    context.PublicationScope,
                    context.SourceEventSequence));
            return validated.IsValid
                ? CandidateSelectionValidationResult.Valid()
                : CandidateSelectionValidationResult.Invalid(
                    validated.Witnesses[0].Code,
                    validated.Witnesses[0].Message);
        }
    }
}
