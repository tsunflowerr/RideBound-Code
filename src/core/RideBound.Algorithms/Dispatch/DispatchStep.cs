using RideBound.Algorithms.Candidates;
using RideBound.Algorithms.Commitments;
using RideBound.Algorithms.Policies;
using RideBound.Algorithms.Shareability;
using RideBound.Application.Commitments;
using RideBound.Application.State;
using RideBound.Domain.Commitments;

namespace RideBound.Algorithms.Dispatch;

public sealed record DispatchStepResult(
    DispatchDecision? Decision,
    OnlineState? StateToStage,
    IReadOnlyList<PromisePublication>? Publications,
    string? FailureMessage)
{
    public bool IsSuccess => Decision is not null;

    public static DispatchStepResult Success(
        DispatchDecision decision,
        OnlineState stateToStage,
        IReadOnlyList<PromisePublication> publications) =>
        new(decision, stateToStage, publications, null);

    public static DispatchStepResult Failure(string message) =>
        new(null, null, null, message);
}

public sealed class DispatchStep
{
    private readonly SolverBackedRidePoolingPolicy _policy;
    private readonly CommitmentDecisionValidator _commitmentValidator;
    private readonly ExogenousServiceQualityBreachBridge _breachBridge = new();
    private readonly ShadowAllocator? _shadowAllocator;

    public DispatchStep(
        SolverBackedRidePoolingPolicy policy,
        CommitmentDecisionValidator commitmentValidator,
        ShadowAllocator? shadowAllocator)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(commitmentValidator);
        _policy = policy;
        _commitmentValidator = commitmentValidator;
        _shadowAllocator = shadowAllocator;
    }

    public DispatchStepResult Run(
        CommitmentMechanismContext context,
        CandidateGenerationOptions generationOptions,
        SolverBackedRidePoolingPolicyOptions policyOptions)
    {
        var solved = _policy.Decide(
            context,
            generationOptions,
            policyOptions);

        if (!solved.IsSuccess)
        {
            return DispatchStepResult.Failure(
                solved.Witness!.Message);
        }

        var decision = solved.Decision!;
        var validationPolicies = context.Policies;

        var validation = _commitmentValidator.Validate(
            new CommitmentValidationContext(
                context.BeforeEventState,
                context.ReducedState,
                decision.ProposedState,
                validationPolicies,
                context.PublicationScope,
                context.SourceEventSequence));

        if (!validation.IsValid)
        {
            var witness = validation.Witnesses[0];
            return DispatchStepResult.Failure(
                $"{witness.Code}: {witness.Message}");
        }

        var stateToStage = validation.ValidatedState!;
        IReadOnlyList<PromisePublication> publications = validation.Publications;

        if (decision.GenerationDiagnostics is { } diagnostics
            && diagnostics.ExogenousServiceQualityBreaches.Count != 0)
        {
            var bridged = _breachBridge.Apply(
                context.ReducedState,
                stateToStage,
                diagnostics,
                validationPolicies,
                context.SourceEventSequence);

            if (!bridged.IsSuccess)
            {
                return DispatchStepResult.Failure(
                    $"EXOGENOUS_BREACH_BRIDGE_FAILED: {bridged.Error}");
            }

            stateToStage = bridged.State!;
        }

        // Shadow: khách được báo giờ lần đầu trong lượt này được xếp nhóm ngay, để lượt sau đọc được nhóm đó.
        if (_shadowAllocator is not null)
        {
            var opened = publications
                .Where(value => value.Entry.Kind == CommitmentLedgerEntryKind.InitialPromise)
                .Select(value => value.Entry.PublishedPromise.Projection.RequestId)
                .ToArray();
            stateToStage = _shadowAllocator.Allocate(
                stateToStage,
                opened,
                stateToStage.Run.SimulationTime);
        }

        return DispatchStepResult.Success(
            decision,
            stateToStage,
            publications);
    }
}
