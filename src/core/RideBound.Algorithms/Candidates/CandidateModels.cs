using RideBound.Application.Commitments;
using RideBound.Domain.Common;
using RideBound.Domain.Routes;
using RideBound.Domain.Validation;

namespace RideBound.Algorithms.Candidates;

public sealed record ScheduledStop(
    StopId StopId,
    SimTime ArrivalTime,
    SimTime ServiceStartTime,
    SimTime DepartureTime);

public sealed record CandidateSchedule(
    IReadOnlyList<ScheduledStop> Stops,
    long OperationalCost);

public enum RelocationRole
{
    Donor,
    Receiver,
}

public sealed record InsertionCandidate(
    string CandidateId,
    VehicleId VehicleId,
    RoutePlan Route,
    IReadOnlyList<RequestId> NewRequestIds,
    CandidateSchedule Schedule,
    bool IsNoOp,
    long? CertifiedForwardSlackMilliseconds = null,
    RequestId? RelocatedRequestId = null,
    RelocationRole? RelocationRole = null);

public sealed record CandidatePruneWitness(
    string CandidateId,
    VehicleId VehicleId,
    IReadOnlyList<RequestId> NewRequestIds,
    string Code,
    string Message,
    PhysicalViolationWitness? PhysicalWitness = null,
    IReadOnlyList<CommitmentValidationWitness>? CommitmentWitnesses = null);

public sealed record VehicleCandidateSet(
    VehicleId VehicleId,
    IReadOnlyList<InsertionCandidate> Candidates,
    IReadOnlyList<CandidatePruneWitness> PrunedCandidates,
    VehicleCandidateLoss? Loss = null);

public sealed record VehicleCandidateLoss(long ExplorationWorkUnits);

public sealed record RelocationCandidateLoss(
    VehicleId DonorVehicleId,
    long WorkUnits);

public sealed record ExogenousServiceQualityBreach(
    VehicleId VehicleId,
    RequestId RequestId,
    string Code,
    string Dimension,
    long ContractualMilliseconds,
    long ExogenousMilliseconds);

public sealed record CandidateGenerationDiagnostics(
    IReadOnlyList<VehicleCandidateLoss> VehicleLosses,
    IReadOnlyList<ExogenousServiceQualityBreach> ExogenousServiceQualityBreaches,
    IReadOnlyList<RelocationCandidateLoss>? RelocationLosses = null);

public sealed record CandidateGenerationResult
{
    private CandidateGenerationResult(
        IReadOnlyList<VehicleCandidateSet>? vehicleCandidates,
        CandidateGenerationDiagnostics? diagnostics,
        CandidateGenerationWitness? witness)
    {
        VehicleCandidates = vehicleCandidates;
        Diagnostics = diagnostics;
        Witness = witness;
    }

    public bool IsSuccess => VehicleCandidates is not null;

    public IReadOnlyList<VehicleCandidateSet>? VehicleCandidates { get; }

    public CandidateGenerationDiagnostics? Diagnostics { get; }

    public CandidateGenerationWitness? Witness { get; }

    public static CandidateGenerationResult Success(
        IReadOnlyList<VehicleCandidateSet> vehicleCandidates,
        CandidateGenerationDiagnostics diagnostics) =>
        new(vehicleCandidates, diagnostics, null);

    public static CandidateGenerationResult Failure(
        CandidateGenerationWitness witness) =>
        new(null, null, witness);
}

public sealed record CandidateGenerationWitness(
    string Code,
    string Message);

public sealed record CandidateGenerationOptions
{
    public CandidateGenerationOptions(
        int maximumCandidatesPerVehicle,
        int maximumNewRequestsPerVehicle,
        long maximumExplorationWorkUnits = 100_000,
        WaitingRiderRelocationGenerationOptions? waitingRiderRelocation = null)
    {
        if (maximumCandidatesPerVehicle < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumCandidatesPerVehicle));
        }

        if (maximumNewRequestsPerVehicle < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumNewRequestsPerVehicle));
        }

        if (maximumExplorationWorkUnits is < 1
            or > DomainLimits.MaxCanonicalInteger)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumExplorationWorkUnits));
        }

        MaximumCandidatesPerVehicle = maximumCandidatesPerVehicle;
        MaximumNewRequestsPerVehicle = maximumNewRequestsPerVehicle;
        MaximumExplorationWorkUnits = maximumExplorationWorkUnits;
        WaitingRiderRelocation = waitingRiderRelocation;
    }

    public int MaximumCandidatesPerVehicle { get; }

    public int MaximumNewRequestsPerVehicle { get; }

    public long MaximumExplorationWorkUnits { get; }

    public WaitingRiderRelocationGenerationOptions? WaitingRiderRelocation { get; }
}

public sealed record WaitingRiderRelocationGenerationOptions
{
    public WaitingRiderRelocationGenerationOptions(int? maximumTargetVehicles = null)
    {
        if (maximumTargetVehicles is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumTargetVehicles));
        }

        MaximumTargetVehicles = maximumTargetVehicles;
    }

    public int? MaximumTargetVehicles { get; }
}

public static class CandidateGenerationFailureCodes
{
    public const string ActiveRouteInfeasible = "ACTIVE_ROUTE_INFEASIBLE";
    public const string TravelSnapshotRequired = "TRAVEL_SNAPSHOT_REQUIRED";
    public const string PlanVersionOverflow = "PLAN_VERSION_OVERFLOW";
    public const string ScheduleEvaluationFailed = "SCHEDULE_EVALUATION_FAILED";
    public const string SlackProfileFailed = "SLACK_PROFILE_FAILED";
}
