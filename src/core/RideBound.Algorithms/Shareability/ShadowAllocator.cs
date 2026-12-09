using RideBound.Application.Scheduling;
using RideBound.Application.State;
using RideBound.Domain.Commitments;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;

namespace RideBound.Algorithms.Shareability;

// Đầu vào Shadow của một lượt chạy: mạng đường, hệ số thời gian theo khung giờ, nhu cầu giờ trước, ngưỡng θ.
public sealed record ShadowAllocationInputs(
    ShareabilityNetwork Network,
    double Kappa,
    IReadOnlyList<double> Factors,
    double PickupWindowMilliseconds,
    double StrideMilliseconds,
    double IntervalMilliseconds,
    double Alpha,
    double Phi,
    double Sampled,
    IReadOnlyList<double> PriorOrigin,
    IReadOnlyList<double> PriorDestination,
    double Threshold,
    long BinMilliseconds,
    IReadOnlyDictionary<string, int> NetworkNodes);

// Xếp nhóm Shadow cho các khách vừa được báo giờ lần đầu trong một lượt điều phối.
public sealed class ShadowAllocator
{
    private readonly ShadowAllocationInputs _inputs;
    private readonly RouteScheduleProjector _projector;
    private readonly int[] _identity;

    public ShadowAllocator(ShadowAllocationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        _inputs = inputs;
        _projector = new RouteScheduleProjector();
        _identity = Enumerable.Range(0, inputs.Network.NodeCount).ToArray();
    }

    // Với từng khách mới: tính lịch tuyến của xe nhận khách, chấm điểm Shadow rồi ghi nhóm vào sổ cam kết.
    public OnlineState Allocate(
        OnlineState state,
        IReadOnlyCollection<RequestId> opened,
        SimTime evaluationTime)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(opened);

        if (opened.Count == 0)
        {
            return state;
        }

        var travelTimes = state.TravelTimes
            ?? throw new InvalidOperationException("Shadow scoring needs a travel snapshot.");
        var rates = Rates(state);
        var scorer = new ShareabilityScorer(
            _inputs.Network,
            new ShareabilityCell(
                _inputs.Kappa,
                _inputs.Factors,
                _identity,
                _inputs.PickupWindowMilliseconds,
                _inputs.StrideMilliseconds,
                rates,
                Oracle: false));
        var ledger = state.Commitments;
        var openedSet = opened.ToHashSet();

        foreach (var requestId in opened.OrderBy(value => value.Value, StringComparer.Ordinal))
        {
            var request = state.Run.Requests[requestId];
            var vehicle = state.Run.Vehicles[
                request.AssignedVehicleId
                ?? throw new InvalidOperationException("A promised rider has a vehicle.")];
            var route = vehicle.Route.RemainingStops.ToArray();
            var schedule = _projector.Project(state.Run, vehicle, vehicle.Route, travelTimes, evaluationTime);

            if (!schedule.IsSuccess)
            {
                throw new InvalidOperationException(
                    "Shadow scoring could not project the promised route: " + schedule.Failure!.Message);
            }

            var projected = schedule.Schedule!.Stops;
            var pickupService = new Dictionary<RequestId, SimTime>();

            for (var index = 0; index < route.Length; index++)
            {
                if (route[index].Kind == RouteStopKind.Pickup)
                {
                    pickupService[route[index].RequestId!.Value] = projected[index].ServiceStartTime;
                }
            }

            var stops = new ShareabilityStop[route.Length];
            int pickupIndex = -1, dropIndex = -1;

            for (var index = 0; index < route.Length; index++)
            {
                var stop = route[index];
                var riderId = stop.RequestId
                    ?? throw new InvalidOperationException("Shadow scoring does not handle waypoints.");
                var rider = state.Run.Requests[riderId];
                var time = projected[index].ServiceStartTime.Milliseconds;
                var promised = ledger.Histories.ContainsKey(riderId);
                double headroom;

                // Thời gian dư: điểm đón đã báo giờ thì 0; điểm trả của khách cũ còn bị chặn bởi hạn mức còn lại.
                if (stop.Kind == RouteStopKind.Pickup)
                {
                    headroom = promised ? 0 : Math.Max(0, rider.LatestPickup.Milliseconds - time);
                    pickupIndex = riderId == requestId ? index : pickupIndex;
                }
                else
                {
                    var pickup = rider.Lifecycle == RequestLifecycle.Onboard
                        ? rider.ActualPickupTime
                            ?? throw new InvalidOperationException("An onboard rider has a pickup time.")
                        : pickupService[riderId];
                    double physical = Math.Max(
                        0,
                        pickup.Milliseconds + rider.MaxRideTime.Milliseconds - time);
                    headroom = !promised || openedSet.Contains(riderId)
                        ? physical
                        : Math.Min(physical, Math.Max(0, Allowance(ledger, rider) - Spent(ledger, riderId)));
                    dropIndex = riderId == requestId ? index : dropIndex;
                }

                stops[index] = new ShareabilityStop(
                    NetworkNode(stop.NodeId),
                    stop.Kind == RouteStopKind.Pickup,
                    time,
                    headroom,
                    checked((int)rider.PartySize));
            }

            var (startNode, startTime, arc) = Start(vehicle.Position, travelTimes, evaluationTime);
            var score = scorer.Score(new ShareabilityContext(
                evaluationTime.Milliseconds,
                checked((int)(evaluationTime.Milliseconds / _inputs.BinMilliseconds)),
                startNode,
                startTime,
                arc,
                checked((int)vehicle.OccupiedSeats),
                checked((int)vehicle.Capacity),
                stops,
                pickupIndex,
                dropIndex,
                Dwell: 0));
            ledger = ledger.WithShadowAllocation(requestId, ShadowAllocation.From(score.Score, _inputs.Threshold));
        }

        return state with { Commitments = ledger };
    }

    // Cường độ nhu cầu theo vùng, tính từ mọi yêu cầu đã xuất hiện đến lúc này.
    private ZoneDemandRates Rates(OnlineState state)
    {
        var requests = state.Run.Requests.Values.ToArray();
        return ZoneDemandRates.Create(
            _inputs.Network,
            requests.Select(value => (double)value.ArrivalTime.Milliseconds).ToArray(),
            requests.Select(value => _inputs.Network.ZoneOf(NetworkNode(value.OriginNodeId))).ToArray(),
            requests.Select(value => _inputs.Network.ZoneOf(NetworkNode(value.DestinationNodeId))).ToArray(),
            _inputs.PriorOrigin,
            _inputs.PriorDestination,
            _inputs.Phi,
            _inputs.Alpha,
            _inputs.Sampled,
            _inputs.IntervalMilliseconds);
    }

    // Hạn mức của khách đã có nhóm từ lượt trước: 0 nếu Guaranteed, cả khoảng dự phòng nếu Allowed.
    private static long Allowance(CommitmentLedger ledger, RideRequest rider)
    {
        var allocation = ledger.ShadowAllocationOf(rider.Id)
            ?? throw new InvalidOperationException("A promised rider has a shadow class.");
        return allocation.Class == ShadowAllocationClass.Guaranteed
            ? 0
            : CommitmentPolicy.SlackProportionalLimit(
                ledger.Histories[rider.Id].Entries[0].PublishedPromise.Projection,
                rider.MaxRideTime,
                1000);
    }

    // Phần hạn mức đã dùng: tổng độ lớn các thay đổi giờ trả do điều phối, lấy từ sổ cam kết.
    private static long Spent(CommitmentLedger ledger, RequestId requestId) =>
        ledger.Histories[requestId].Current.BudgetAfter.DropEtaTotalMs;

    // Điểm xuất phát của xe: nút đang đứng, hoặc nút cuối của cạnh đang chạy kèm giờ tới nút đó.
    private (int Node, double Time, ShareabilityArc? Arc) Start(
        VehiclePosition position,
        Domain.Validation.ITravelTimeLookup travelTimes,
        SimTime evaluationTime)
    {
        switch (position)
        {
            case NodePosition node:
                return (NetworkNode(node.NodeId), evaluationTime.Milliseconds, null);
            case EdgeProgressPosition edge:
                // Thời gian đi nốt phần cạnh còn lại, làm tròn lên, giống cách RouteScheduleProjector tính.
                if (!travelTimes.TryGetTravelTime(edge.FromNodeId, edge.ToNodeId, out var full))
                {
                    throw new InvalidOperationException("The current edge is not in the snapshot.");
                }

                var product = checked(full.Milliseconds * (1000 - edge.ProgressPermille));
                var remaining = product / 1000 + (product % 1000 == 0 ? 0 : 1);
                var time = travelTimes.Arrive(evaluationTime, evaluationTime, new Duration(remaining));
                return (
                    NetworkNode(edge.ToNodeId),
                    time.Milliseconds,
                    new ShareabilityArc(NetworkNode(edge.FromNodeId), checked((int)edge.ProgressPermille)));
            default:
                throw new InvalidOperationException("Vehicle position type is unsupported.");
        }
    }

    // Đổi mã nút của lượt chạy sang chỉ số nút trong mạng dùng để tính điểm.
    internal int NetworkNode(NodeId node) =>
        _inputs.NetworkNodes.TryGetValue(node.Value, out var index)
            ? index
            : throw new InvalidOperationException($"Node '{node.Value}' is not in shadowAllocation.networkNodes.");
}
