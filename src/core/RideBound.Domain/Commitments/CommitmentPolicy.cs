using System.Collections.Frozen;
using RideBound.Domain.Common;

namespace RideBound.Domain.Commitments;

[Flags]
public enum CommitmentPhase
{
    None = 0,
    Accepted = 1,
    WaitingPickup = 2,
    Onboard = 4,
    AllActive = Accepted | WaitingPickup | Onboard,
}

[Flags]
public enum PromiseLock
{
    None = 0,
    Vehicle = 1,
    PickupStop = 2,
    PickupEta = 8,
}

public sealed record CommitmentDimensionLimit
{
    public CommitmentDimensionLimit(
        CommitmentDimension dimension,
        long? hardLimit,
        CommitmentPhase applicablePhases)
    {
        if (!Enum.IsDefined(dimension))
        {
            throw new ArgumentOutOfRangeException(nameof(dimension));
        }

        if (hardLimit is < 0 or > DomainLimits.MaxCanonicalInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(hardLimit));
        }

        if (applicablePhases == CommitmentPhase.None
            || (applicablePhases & ~CommitmentPhase.AllActive) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(applicablePhases));
        }

        Dimension = dimension;
        HardLimit = hardLimit;
        ApplicablePhases = applicablePhases;
    }

    public CommitmentDimension Dimension { get; }

    public long? HardLimit { get; }

    public CommitmentPhase ApplicablePhases { get; }
}

public sealed class CommitmentPolicy
{
    private readonly FrozenDictionary<
        CommitmentDimension,
        CommitmentDimensionLimit> _limits;

    public CommitmentPolicy(
        string policyId,
        IEnumerable<CommitmentDimensionLimit> limits,
        PromiseLock finalConfirmationLocks = PromiseLock.None,
        PromiseLock ratchetLocks = PromiseLock.None,
        int? dropEtaBudgetSlackPermille = null,
        int? dropEtaDeadlineSlackPermille = null,
        bool waitingRiderRelocation = false,
        bool dropEtaShadowAllocation = false)
    {
        ArgumentNullException.ThrowIfNull(limits);
        PolicyId = DomainIdentifier.Require(policyId, nameof(policyId));
        var materialized = limits.ToArray();
        const PromiseLock allLocks =
            PromiseLock.Vehicle
            | PromiseLock.PickupStop
            | PromiseLock.PickupEta;

        if (materialized.Length != CommitmentDimensionVocabulary.Ordered.Count
            || materialized
                .Select(value => value.Dimension)
                .Distinct()
                .Count() != CommitmentDimensionVocabulary.Ordered.Count)
        {
            throw new ArgumentException(
                "A commitment policy must define every dimension exactly once.",
                nameof(limits));
        }

        if ((finalConfirmationLocks & ~allLocks) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(finalConfirmationLocks));
        }

        if ((ratchetLocks & ~PromiseLock.PickupEta) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ratchetLocks),
                "Only the pickup ETA lock can be relaxed to a ratchet.");
        }

        if (dropEtaBudgetSlackPermille is int budgetPermille
            && budgetPermille is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dropEtaBudgetSlackPermille),
                "A slack-proportional budget must be 1 to 1000 permille.");
        }

        if (dropEtaDeadlineSlackPermille is int deadlinePermille
            && deadlinePermille is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dropEtaDeadlineSlackPermille),
                "A slack-proportional deadline must be 1 to 1000 permille.");
        }

        if (dropEtaBudgetSlackPermille is not null
            && materialized.Single(value => value.Dimension == CommitmentDimension.DropEtaTotalMs)
                .HardLimit is not null)
        {
            throw new ArgumentException(
                "A slack-proportional budget replaces the fixed drop_eta_total_ms hard limit.",
                nameof(dropEtaBudgetSlackPermille));
        }

        if (waitingRiderRelocation
            && (finalConfirmationLocks & PromiseLock.Vehicle) != 0)
        {
            throw new ArgumentException(
                "Waiting-rider relocation cannot keep a vehicle lock at final confirmation.",
                nameof(waitingRiderRelocation));
        }

        if (waitingRiderRelocation
            && materialized.Single(value => value.Dimension == CommitmentDimension.VehicleSwitchCount)
                is { HardLimit: 0 } switchLimit
            && (switchLimit.ApplicablePhases & CommitmentPhase.WaitingPickup) != 0)
        {
            throw new ArgumentException(
                "Waiting-rider relocation cannot run under a zero vehicle_switch_count limit "
                + "for waiting riders.",
                nameof(waitingRiderRelocation));
        }

        if (dropEtaShadowAllocation
            && !ShadowScalesOneLimit(dropEtaBudgetSlackPermille, dropEtaDeadlineSlackPermille))
        {
            throw new ArgumentException(
                "Shadow allocation scales one 1000-permille slack-proportional budget or deadline.",
                nameof(dropEtaShadowAllocation));
        }

        _limits = materialized.ToFrozenDictionary(value => value.Dimension);
        FinalConfirmationLocks = finalConfirmationLocks;
        RatchetLocks = ratchetLocks;
        DropEtaBudgetSlackPermille = dropEtaBudgetSlackPermille;
        DropEtaDeadlineSlackPermille = dropEtaDeadlineSlackPermille;
        WaitingRiderRelocation = waitingRiderRelocation;
        DropEtaShadowAllocation = dropEtaShadowAllocation;
    }

    // Shadow chỉ dùng được khi chính sách có đúng một giới hạn 1000 phần nghìn (hạn mức cộng dồn hoặc hạn chót).
    public static bool ShadowScalesOneLimit(int? budgetSlackPermille, int? deadlineSlackPermille) =>
        (budgetSlackPermille == 1000 && deadlineSlackPermille is null)
        || (deadlineSlackPermille == 1000 && budgetSlackPermille is null);

    // round(permille / 1000 * δ), với δ = max(0, giờ đón + thời gian ngồi xe tối đa - giờ trả) ở lần báo giờ đầu.
    public static long SlackProportionalLimit(
        PromiseProjection initialPromise,
        Duration maximumRideTime,
        int permille)
    {
        ArgumentNullException.ThrowIfNull(initialPromise);

        if (permille is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(permille));
        }

        var slack = Math.Max(
            0L,
            initialPromise.PickupEta.Milliseconds
                + maximumRideTime.Milliseconds
                - initialPromise.DropEta.Milliseconds);

        return (long)Math.Round(
            permille / 1000.0 * slack,
            MidpointRounding.AwayFromZero);
    }

    // Độ nới hạn chót giờ trả: 0 với nhóm Guaranteed, còn lại theo tỉ lệ của δ; null khi không có hạn chót.
    public Duration? DeadlineSlackFor(
        PromiseProjection? initialPromise,
        Duration maximumRideTime,
        ShadowAllocation? shadowAllocation = null)
    {
        if (DropEtaDeadlineSlackPermille is not int permille)
        {
            return null;
        }

        if (initialPromise is null)
        {
            throw new ArgumentException(
                "A slack-proportional deadline requires the initial promise.",
                nameof(initialPromise));
        }

        return IsGuaranteed(shadowAllocation)
            ? new Duration(0)
            : new Duration(SlackProportionalLimit(initialPromise, maximumRideTime, permille));
    }

    // Hạn mức cộng dồn của khách: 0 với nhóm Guaranteed, còn lại theo tỉ lệ của δ; null khi không dùng.
    public long? DropEtaTotalLimitFor(
        PromiseProjection? initialPromise,
        Duration maximumRideTime,
        ShadowAllocation? shadowAllocation = null)
    {
        if (DropEtaBudgetSlackPermille is not int permille)
        {
            return null;
        }

        if (initialPromise is null)
        {
            throw new ArgumentException(
                "A slack-proportional budget requires the initial promise.",
                nameof(initialPromise));
        }

        return IsGuaranteed(shadowAllocation)
            ? 0
            : SlackProportionalLimit(initialPromise, maximumRideTime, permille);
    }

    // Chỉ đúng khi chính sách dùng Shadow và khách thuộc nhóm Guaranteed; dùng Shadow mà khách chưa có nhóm là lỗi.
    private bool IsGuaranteed(ShadowAllocation? shadowAllocation)
    {
        if (!DropEtaShadowAllocation)
        {
            return false;
        }

        return shadowAllocation?.Class switch
        {
            ShadowAllocationClass.Guaranteed => true,
            ShadowAllocationClass.Allowed => false,
            _ => throw new InvalidOperationException(
                "A shadow-allocated policy needs the rider's class."),
        };
    }

    public bool DropEtaShadowAllocation { get; }

    /// <summary>True when a rule of this policy reads the rider's initial promise.</summary>
    public bool ReadsInitialPromise =>
        DropEtaDeadlineSlackPermille is not null
        || DropEtaBudgetSlackPermille is not null;

    public string PolicyId { get; }

    public IReadOnlyDictionary<
        CommitmentDimension,
        CommitmentDimensionLimit> Limits => _limits;

    public PromiseLock FinalConfirmationLocks { get; }

    public PromiseLock RatchetLocks { get; }

    public int? DropEtaBudgetSlackPermille { get; }

    public int? DropEtaDeadlineSlackPermille { get; }

    public bool WaitingRiderRelocation { get; }
}
