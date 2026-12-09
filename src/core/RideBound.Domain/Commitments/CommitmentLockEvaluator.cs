using RideBound.Domain.Common;
using RideBound.Domain.Requests;

namespace RideBound.Domain.Commitments;

public sealed record CommitmentLockWitness(
    RequestId RequestId,
    string Dimension,
    string Rule);

public sealed class CommitmentLockEvaluator
{
    public const string DeadlineCapRule = "deadline_cap";

    public IReadOnlyList<CommitmentLockWitness> Evaluate(
        RideRequest request,
        PublishedPromise previous,
        PromiseProjection exogenous,
        PromiseProjection candidate,
        CommitmentPolicy policy,
        PromiseProjection? anchor = null,
        ShadowAllocation? shadowAllocation = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(exogenous);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(policy);

        if (previous.Projection.RequestId != request.Id
            || exogenous.RequestId != request.Id
            || candidate.RequestId != request.Id)
        {
            throw new ArgumentException(
                "Lock evaluation request and promise identities must match.");
        }

        var acceptedLocks = policy.WaitingRiderRelocation
            && request.Lifecycle == RequestLifecycle.WaitingPickup
                ? PromiseLock.None
                : PromiseLock.Vehicle;
        var rules = new List<(PromiseLock Locks, string Rule)>
        {
            (acceptedLocks, "accepted_assignment"),
        };

        if (request.Lifecycle == RequestLifecycle.Onboard)
        {
            rules.Add(
                (PromiseLock.Vehicle | PromiseLock.PickupStop | PromiseLock.PickupEta, "onboard"));
        }

        if (request.Lifecycle == RequestLifecycle.WaitingPickup
            && policy.FinalConfirmationLocks != PromiseLock.None)
        {
            rules.Add((policy.FinalConfirmationLocks, "final_confirmation"));
        }

        var witnesses = new List<CommitmentLockWitness>();

        foreach (var (locks, rule) in rules)
        {
            AddWitnesses(
                witnesses,
                request.Id,
                exogenous,
                candidate,
                locks,
                rule,
                policy.RatchetLocks);
        }

        var ordered = witnesses
            .Distinct()
            .OrderBy(value => value.Dimension, StringComparer.Ordinal)
            .ThenBy(value => value.Rule, StringComparer.Ordinal)
            .ToList();

        if (policy.DropEtaDeadlineSlackPermille is not null)
        {
            AddDeadlineWitness(
                ordered,
                request,
                exogenous,
                candidate,
                anchor,
                policy,
                shadowAllocation);
        }

        return ordered.ToArray();
    }

    private static void AddWitnesses(
        ICollection<CommitmentLockWitness> witnesses,
        RequestId requestId,
        PromiseProjection previous,
        PromiseProjection candidate,
        PromiseLock locks,
        string rule,
        PromiseLock ratchetLocks)
    {
        if ((locks & PromiseLock.Vehicle) != 0
            && previous.VehicleId != candidate.VehicleId)
        {
            witnesses.Add(
                new CommitmentLockWitness(requestId, "vehicle_id", rule));
        }

        if ((locks & PromiseLock.PickupStop) != 0
            && (previous.PickupStopId != candidate.PickupStopId
                || previous.PickupNodeId != candidate.PickupNodeId))
        {
            witnesses.Add(
                new CommitmentLockWitness(requestId, "pickup_stop", rule));
        }

        if ((locks & PromiseLock.PickupEta) != 0
            && Violates(
                previous.PickupEta,
                candidate.PickupEta,
                (ratchetLocks & PromiseLock.PickupEta) != 0))
        {
            witnesses.Add(
                new CommitmentLockWitness(requestId, "pickup_eta_ms", rule));
        }
    }

    private static void AddDeadlineWitness(
        ICollection<CommitmentLockWitness> witnesses,
        RideRequest request,
        PromiseProjection exogenous,
        PromiseProjection candidate,
        PromiseProjection? anchor,
        CommitmentPolicy policy,
        ShadowAllocation? shadowAllocation)
    {
        if (anchor is null)
        {
            throw new ArgumentException(
                "A drop ETA deadline requires the initial promise anchor.",
                nameof(anchor));
        }

        if (anchor.RequestId != request.Id)
        {
            throw new ArgumentException(
                "Deadline anchor identity must match the request.",
                nameof(anchor));
        }

        var slack = policy.DeadlineSlackFor(anchor, request.MaxRideTime, shadowAllocation)
            ?? throw new InvalidOperationException("A deadline rule has no slack.");

        var shift = candidate.DropEta.Milliseconds - anchor.DropEta.Milliseconds;

        // The kept route has candidate == exogenous, so the deadline never rejects it.
        if (shift > slack.Milliseconds
            && candidate.DropEta.Milliseconds > exogenous.DropEta.Milliseconds)
        {
            witnesses.Add(
                new CommitmentLockWitness(request.Id, "drop_eta_ms", DeadlineCapRule));
        }
    }

    private static bool Violates(SimTime before, SimTime after, bool ratcheted) =>
        ratcheted
            ? after.Milliseconds > before.Milliseconds
            : after != before;
}
