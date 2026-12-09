using RideBound.Algorithms.Candidates;
using RideBound.Application.State;
using RideBound.Application.Travel;
using RideBound.Domain.Commitments;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;
using RideBound.Domain.Runs;
using RideBound.Domain.Validation;
using RideBound.Domain.Vehicles;

namespace RideBound.Algorithms.Tests.Candidates;

public sealed class ExogenousServiceQualityTests
{
    private static readonly RequestId Incumbent = new("request-1");
    private static readonly RequestId Newcomer = new("request-2");

    private readonly InsertionCandidateGenerator _generator = new();

    [Fact]
    public void Traffic_that_breaches_a_committed_ride_time_keeps_the_safety_no_op()
    {
        var state = CommittedState();

        var result = _generator.Generate(
            state,
            new CandidateGenerationOptions(100, 1));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        var candidates = Assert.Single(result.VehicleCandidates!).Candidates;
        Assert.Single(candidates, value => value.IsNoOp);
    }

    [Fact]
    public void The_breach_is_reported_with_its_contractual_and_exogenous_values()
    {
        var state = CommittedState();

        var result = _generator.Generate(
            state,
            new CandidateGenerationOptions(100, 1));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        var breach = Assert.Single(
            result.Diagnostics!.ExogenousServiceQualityBreaches);
        Assert.Equal(AlgorithmTestData.VehicleOne, breach.VehicleId);
        Assert.Equal(Incumbent, breach.RequestId);
        Assert.Equal(PhysicalViolationCodes.MaxRideTime, breach.Code);
        Assert.Equal(150, breach.ContractualMilliseconds);
        Assert.Equal(5_000, breach.ExogenousMilliseconds);
    }

    [Fact]
    public void A_route_that_meets_every_deadline_reports_no_breach()
    {
        var state = CommittedState(maxRideTime: 10_000);

        var result = _generator.Generate(
            state,
            new CandidateGenerationOptions(100, 1));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        Assert.Empty(result.Diagnostics!.ExogenousServiceQualityBreaches);
    }

    [Fact]
    public void Every_changed_candidate_is_judged_against_the_contractual_bound()
    {
        var state = CommittedState(withPendingRequest: true);

        var result = _generator.Generate(
            state,
            new CandidateGenerationOptions(100, 1));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        var vehicle = Assert.Single(result.VehicleCandidates!);

        var pruned = vehicle.PrunedCandidates
            .Where(value => value.Code == PhysicalViolationCodes.MaxRideTime)
            .ToArray();
        Assert.NotEmpty(pruned);
        Assert.All(
            pruned,
            value =>
            {
                Assert.Equal(Incumbent, value.PhysicalWitness?.RequestId);
                Assert.Equal(150, value.PhysicalWitness?.Expected);
            });

        // The no-op survives regardless; that is the whole point of the relief.
        Assert.Single(vehicle.Candidates, value => value.IsNoOp);
    }

    [Fact]
    public void The_breached_incumbent_leaves_the_vehicle_with_only_the_no_op()
    {
        var state = CommittedState(withPendingRequest: true);

        var result = _generator.Generate(
            state,
            new CandidateGenerationOptions(100, 1));

        Assert.True(result.IsSuccess, result.Witness?.Message);
        var vehicle = Assert.Single(result.VehicleCandidates!);

        Assert.All(vehicle.Candidates, value => Assert.True(value.IsNoOp));
    }

    private static OnlineState CommittedState(
        long maxRideTime = 150,
        bool withPendingRequest = false)
    {
        var incumbent = AlgorithmTestData.PendingRequest(
            Incumbent.Value,
            maxRideTime: maxRideTime);
        var route = RoutePlan.Create(
            new PlanVersion(0),
            0,
            [],
            [
                new RouteStop(
                    new StopId("p-1"),
                    AlgorithmTestData.NodeOne,
                    RouteStopKind.Pickup,
                    Incumbent,
                    new Duration(0)),
                new RouteStop(
                    new StopId("d-1"),
                    AlgorithmTestData.NodeTwo,
                    RouteStopKind.DropOff,
                    Incumbent,
                    new Duration(0)),
            ]).Value!;
        var vehicle = VehicleState.Create(
            AlgorithmTestData.VehicleOne,
            4,
            0,
            new NodePosition(AlgorithmTestData.NodeZero),
            [],
            [],
            route,
            1).Value!;

        var run = RideBoundRun.Create(
            AlgorithmTestData.RunId,
            AlgorithmTestData.ScenarioId,
            new SimTime(1_000));
        run = run.AddRequest(incumbent).Value!;

        if (withPendingRequest)
        {
            run = run.AddRequest(
                AlgorithmTestData.PendingRequest(
                    Newcomer.Value,
                    origin: AlgorithmTestData.NodeThree,
                    destination: AlgorithmTestData.NodeTwo)).Value!;
        }

        run = run.BootstrapVehicle(vehicle).Value!;
        run = run.AcceptRequest(Incumbent, AlgorithmTestData.VehicleOne).Value!;
        run = run.ConfirmWaitingPickup(Incumbent).Value!;

        var travel = TravelTimeSnapshot.Create(
            1,
            new string('a', 64),
            SlowedArcs()).Value!;

        return new OnlineState(
            run,
            travel,
            1,
            travel.SnapshotHash,
            CommitmentLedger.Empty);
    }

    private static IReadOnlyList<KeyValuePair<TravelArc, Duration>> SlowedArcs()
    {
        var arcs = AlgorithmTestData.CompleteArcs()
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        arcs[new TravelArc(AlgorithmTestData.NodeOne, AlgorithmTestData.NodeTwo)] =
            new Duration(5_000);
        arcs[new TravelArc(AlgorithmTestData.NodeOne, AlgorithmTestData.NodeThree)] =
            new Duration(4_000);
        arcs[new TravelArc(AlgorithmTestData.NodeThree, AlgorithmTestData.NodeTwo)] =
            new Duration(4_000);
        return arcs.ToArray();
    }
}
