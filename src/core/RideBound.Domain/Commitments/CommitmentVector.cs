using RideBound.Domain.Common;

namespace RideBound.Domain.Commitments;

public sealed record CommitmentVector
{
    public CommitmentVector(
        long pickupEtaTotalMs,
        long dropEtaTotalMs,
        long vehicleSwitchCount,
        long pickupStopSwitchCount,
        long dropStopSwitchCount)
    {
        var values = new[]
        {
            pickupEtaTotalMs,
            dropEtaTotalMs,
            vehicleSwitchCount,
            pickupStopSwitchCount,
            dropStopSwitchCount,
        };

        if (values.Any(value => value is < 0 or > DomainLimits.MaxCanonicalInteger))
        {
            throw new ArgumentOutOfRangeException(
                nameof(pickupEtaTotalMs),
                "Commitment vector values must be canonical non-negative integers.");
        }

        PickupEtaTotalMs = pickupEtaTotalMs;
        DropEtaTotalMs = dropEtaTotalMs;
        VehicleSwitchCount = vehicleSwitchCount;
        PickupStopSwitchCount = pickupStopSwitchCount;
        DropStopSwitchCount = dropStopSwitchCount;
    }

    public long PickupEtaTotalMs { get; }

    public long DropEtaTotalMs { get; }

    public long VehicleSwitchCount { get; }

    public long PickupStopSwitchCount { get; }

    public long DropStopSwitchCount { get; }

    public static CommitmentVector Zero { get; } =
        new(0, 0, 0, 0, 0);

    public long Get(CommitmentDimension dimension) =>
        dimension switch
        {
            CommitmentDimension.PickupEtaTotalMs => PickupEtaTotalMs,
            CommitmentDimension.DropEtaTotalMs => DropEtaTotalMs,
            CommitmentDimension.VehicleSwitchCount => VehicleSwitchCount,
            CommitmentDimension.PickupStopSwitchCount =>
                PickupStopSwitchCount,
            CommitmentDimension.DropStopSwitchCount => DropStopSwitchCount,
            _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
        };

    public DomainResult<CommitmentVector> Add(CommitmentVector delta)
    {
        ArgumentNullException.ThrowIfNull(delta);
        var values = new long[CommitmentDimensionVocabulary.Ordered.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var dimension = CommitmentDimensionVocabulary.Ordered[index];
            var before = Get(dimension);
            var addition = delta.Get(dimension);

            if (before > DomainLimits.MaxCanonicalInteger - addition)
            {
                return DomainResult<CommitmentVector>.Fail(
                    CommitmentFailureCodes.VectorOverflow,
                    "Commitment vector addition exceeds the canonical integer range.",
                    dimension: CommitmentDimensionVocabulary.ToProtocolValue(
                        dimension));
            }

            values[index] = before + addition;
        }

        return DomainResult<CommitmentVector>.Success(
            new CommitmentVector(
                values[0],
                values[1],
                values[2],
                values[3],
                values[4]));
    }
}

public static class CommitmentFailureCodes
{
    public const string VectorOverflow = "COMMITMENT_VECTOR_OVERFLOW";
    public const string InvalidPromise = "INVALID_PROMISE";
    public const string PromiseProjectionFailed = "PROMISE_PROJECTION_FAILED";
    public const string LedgerConflict = "COMMITMENT_LEDGER_CONFLICT";
    public const string BudgetExceeded = "COMMITMENT_BUDGET_EXCEEDED";
    public const string PhaseLock = "COMMITMENT_PHASE_LOCK";

    public const string DeadlineExceeded = "COMMITMENT_DEADLINE_EXCEEDED";

    public const string VehicleHasNoFeasibleCandidate =
        "C1_VEHICLE_HAS_NO_FEASIBLE_CANDIDATE";

    public const string SafetyNoOpRejected = "COMMITMENT_SAFETY_NOOP_REJECTED";
}
