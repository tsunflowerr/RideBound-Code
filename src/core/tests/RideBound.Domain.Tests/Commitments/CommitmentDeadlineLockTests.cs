using RideBound.Domain.Commitments;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;

namespace RideBound.Domain.Tests.Commitments;

public sealed class CommitmentDeadlineLockTests
{
    private const long Anchor = 900_000;
    private const long Slack = 30_000;

    private static readonly RequestId Request = new("request-1");
    private static readonly VehicleId Vehicle = new("vehicle-1");
    private static readonly NodeId PickupNode = new("node-pickup");
    private static readonly NodeId DropNode = new("node-drop");
    private static readonly StopId PickupStop = new("stop-pickup");
    private static readonly StopId DropStop = new("stop-drop");

    [Fact]
    public void Without_a_slack_no_deadline_witness_is_produced()
    {
        var far = Projection(Anchor + 10 * Slack);

        var witnesses = Evaluate(Policy(deadline: false), far, far, Projection(Anchor));

        Assert.Empty(witnesses);
    }

    [Fact]
    public void Without_a_slack_the_anchor_may_be_omitted()
    {
        var far = Projection(Anchor + 10 * Slack);

        var witnesses = Evaluate(Policy(deadline: false), far, far, anchor: null);

        Assert.Empty(witnesses);
    }

    [Theory]
    [InlineData(Anchor + Slack, false)]         // exactly on the deadline: allowed
    [InlineData(Anchor + Slack + 1, true)]      // one millisecond past: violation
    [InlineData(Anchor, false)]                 // unchanged
    [InlineData(Anchor - Slack - 1, false)]     // one-sided: earlier is never a violation
    [InlineData(0, false)]                      // one-sided: far earlier is never a violation
    public void One_sided_deadline_rejects_only_a_drop_later_than_anchor_plus_slack(
        long candidateDropMs,
        bool expectViolation)
    {
        var exogenous = Projection(Anchor);
        var candidate = Projection(candidateDropMs);

        var witnesses = Evaluate(Policy(deadline: true), exogenous, candidate, Projection(Anchor));

        if (expectViolation)
        {
            var witness = Assert.Single(witnesses);
            Assert.Equal("drop_eta_ms", witness.Dimension);
            Assert.Equal("deadline_cap", witness.Rule);
            Assert.Equal(Request, witness.RequestId);
        }
        else
        {
            Assert.Empty(witnesses);
        }
    }

    [Fact]
    public void A_deadline_without_an_anchor_fails_loudly()
    {
        var exogenous = Projection(Anchor);

        var error = Assert.Throws<ArgumentException>(
            () => Evaluate(Policy(deadline: true), exogenous, exogenous, anchor: null));

        Assert.Equal("anchor", error.ParamName);
    }

    [Fact]
    public void A_deadline_anchor_for_another_request_fails_loudly()
    {
        var exogenous = Projection(Anchor);
        var foreign = Projection(Anchor, new RequestId("request-2"));

        var error = Assert.Throws<ArgumentException>(
            () => Evaluate(Policy(deadline: true), exogenous, exogenous, foreign));

        Assert.Equal("anchor", error.ParamName);
    }

    [Fact]
    public void Favourable_drift_never_trips_the_deadline_on_the_no_op()
    {
        var early = Projection(Anchor - Slack - 1);

        var witnesses = Evaluate(Policy(deadline: true), early, early, Projection(Anchor));

        Assert.Empty(witnesses);
    }

    [Fact]
    public void A_zero_slack_is_an_exact_deadline()
    {
        // A maximum ride time equal to the anchor ride leaves no slack.
        var anchor = Projection(Anchor);

        Assert.Empty(Evaluate(Policy(deadline: true), anchor, Projection(Anchor), anchor, maxRide: Anchor));
        Assert.Equal(
            "deadline_cap",
            Assert.Single(
                Evaluate(Policy(deadline: true), anchor, Projection(Anchor + 1), anchor, maxRide: Anchor)).Rule);
    }

    [Fact]
    public void The_deadline_witness_follows_a_lock_on_a_later_sorting_dimension()
    {
        var policy = Policy(deadline: true, finalConfirmationLocks: PromiseLock.PickupEta);
        var exogenous = Projection(Anchor);
        var candidate = Projection(Anchor + Slack + 1, pickupMs: 1);

        var witnesses = Evaluate(policy, exogenous, candidate, Projection(Anchor));

        Assert.Collection(
            witnesses,
            witness =>
            {
                Assert.Equal("pickup_eta_ms", witness.Dimension);
                Assert.Equal("final_confirmation", witness.Rule);
            },
            witness =>
            {
                Assert.Equal("drop_eta_ms", witness.Dimension);
                Assert.Equal(CommitmentLockEvaluator.DeadlineCapRule, witness.Rule);
            });
    }

    [Fact]
    public void Extreme_canonical_times_do_not_overflow()
    {
        var zero = Projection(0);
        var max = Projection(DomainLimits.MaxCanonicalInteger);

        Assert.Equal(
            CommitmentLockEvaluator.DeadlineCapRule,
            Assert.Single(Evaluate(Policy(deadline: true), zero, max, zero, maxRide: Slack)).Rule);
        Assert.Empty(Evaluate(Policy(deadline: true), max, zero, max, maxRide: Slack));
    }

    private static IReadOnlyList<CommitmentLockWitness> Evaluate(
        CommitmentPolicy policy,
        PromiseProjection exogenous,
        PromiseProjection candidate,
        PromiseProjection? anchor,
        long maxRide = Anchor + Slack) =>
        new CommitmentLockEvaluator().Evaluate(
            WaitingRequest(maxRide),
            Published(exogenous),
            exogenous,
            candidate,
            policy,
            anchor);

    private static CommitmentPolicy Policy(
        bool deadline,
        PromiseLock finalConfirmationLocks = PromiseLock.None) =>
        new(
            "policy-1",
            CommitmentDimensionVocabulary.Ordered.Select(
                dimension => new CommitmentDimensionLimit(
                    dimension,
                    null,
                    CommitmentPhase.AllActive)),
            finalConfirmationLocks: finalConfirmationLocks,
            dropEtaDeadlineSlackPermille: deadline ? 1000 : null);

    private static RideRequest WaitingRequest(long maxRide)
    {
        var request = RideRequest.CreatePending(
            Request,
            new SimTime(0),
            PickupNode,
            DropNode,
            new SimTime(0),
            new SimTime(600_000),
            new Duration(maxRide),
            1,
            "service-class-1",
            "policy-1").Value!;
        return request.Accept(Vehicle).Value!.ConfirmWaitingPickup().Value!;
    }

    private static PromiseProjection Projection(
        long dropMs,
        RequestId? requestId = null,
        long pickupMs = 0)
    {
        var id = requestId ?? Request;
        return new(
            id,
            Vehicle,
            PickupStop,
            PickupNode,
            DropStop,
            DropNode,
            new SimTime(pickupMs),
            new SimTime(dropMs),
            [
                new PromiseServiceToken(PickupStop, id, RouteStopKind.Pickup),
                new PromiseServiceToken(DropStop, id, RouteStopKind.DropOff),
            ]);
    }

    private static PublishedPromise Published(PromiseProjection projection) =>
        new(new PromiseVersion(1), 1, new SimTime(0), projection);
}
