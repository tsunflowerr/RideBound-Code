using RideBound.Application.State;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;
using RideBound.Domain.Vehicles;

namespace RideBound.Algorithms.Candidates;

public sealed record WaitingRiderRelocationSeed(
    RideRequest Request,
    VehicleState Donor,
    RouteStop Pickup,
    RouteStop DropOff,
    IReadOnlyList<RouteStop> DonorSuffix);

public sealed class WaitingRiderRelocationBuilder
{
    public IReadOnlyList<WaitingRiderRelocationSeed> Eligible(
        OnlineState state,
        VehicleState donor)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(donor);

        var eligible = state.Run.Requests.Values
            .Where(
                request => request.Lifecycle == RequestLifecycle.WaitingPickup
                    && request.AssignedVehicleId == donor.Id
                    && donor.AcceptedRequestIds.Contains(request.Id)
                    && !donor.OnboardRequestIds.Contains(request.Id)
                    && HasExactMutablePair(
                        donor.Route,
                        request.Id))
            .Select(
                request => (
                    Request: request,
                    PickupIndex: IndexOf(donor.Route.MutableSuffix, request.Id, RouteStopKind.Pickup)))
            .OrderBy(value => value.PickupIndex)
            .ThenBy(value => value.Request.Id.Value, StringComparer.Ordinal)
            .Select(value => value.Request)
            .ToArray();
        var suffix = donor.Route.MutableSuffix;

        return eligible
            .Select(
                request => new WaitingRiderRelocationSeed(
                    request,
                    donor,
                    suffix[IndexOf(suffix, request.Id, RouteStopKind.Pickup)],
                    suffix[IndexOf(suffix, request.Id, RouteStopKind.DropOff)],
                    Array.AsReadOnly(
                        suffix.Where(stop => stop.RequestId != request.Id).ToArray())))
            .ToArray();
    }

    public IReadOnlyList<VehicleState> Targets(
        OnlineState state,
        VehicleState donor,
        RideRequest request,
        int? maximumTargets)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(donor);
        ArgumentNullException.ThrowIfNull(request);

        var others = state.Run.Vehicles.Values
            .Where(vehicle => vehicle.Id != donor.Id)
            .OrderBy(vehicle => vehicle.Id.Value, StringComparer.Ordinal)
            .ToArray();

        if (maximumTargets is not int cap || others.Length <= cap)
        {
            return others;
        }

        return others
            .Select(vehicle => (Vehicle: vehicle, Travel: TravelToOrigin(state, vehicle, request)))
            .OrderBy(value => value.Travel)
            .ThenBy(value => value.Vehicle.Id.Value, StringComparer.Ordinal)
            .Take(cap)
            .Select(value => value.Vehicle)
            .OrderBy(vehicle => vehicle.Id.Value, StringComparer.Ordinal)
            .ToArray();
    }

    public static IEnumerable<RoutePlan> ReceiverRoutes(
        VehicleState receiver,
        RouteStop pickup,
        RouteStop dropOff)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        var baseStops = receiver.Route.MutableSuffix;

        for (var pickupIndex = 0; pickupIndex <= baseStops.Count; pickupIndex++)
        {
            for (var dropIndex = pickupIndex + 1; dropIndex <= baseStops.Count + 1; dropIndex++)
            {
                var withPair = new RouteStop[baseStops.Count + 2];
                var source = 0;

                for (var index = 0; index < withPair.Length; index++)
                {
                    withPair[index] = index == pickupIndex
                        ? pickup
                        : index == dropIndex
                            ? dropOff
                            : baseStops[source++];
                }

                var route = receiver.Route.ReplaceMutableSuffix(withPair);

                if (route.IsSuccess)
                {
                    yield return route.Value!;
                }
            }
        }
    }

    private static long TravelToOrigin(OnlineState state, VehicleState vehicle, RideRequest request)
    {
        NodeId? start = vehicle.Position switch
        {
            NodePosition node => node.NodeId,
            EdgeProgressPosition edge => edge.ToNodeId,
            _ => null,
        };

        return start is NodeId from
            && state.TravelTimes!.TryGetTravelTime(from, request.OriginNodeId, out var travel)
                ? travel.Milliseconds
                : long.MaxValue;
    }

    private static int IndexOf(IReadOnlyList<RouteStop> suffix, RequestId requestId, RouteStopKind kind)
    {
        for (var index = 0; index < suffix.Count; index++)
        {
            if (suffix[index].RequestId == requestId && suffix[index].Kind == kind)
            {
                return index;
            }
        }

        throw new InvalidOperationException("An eligible rider must have both stops in the mutable suffix.");
    }

    private static bool HasExactMutablePair(
        RoutePlan route,
        RequestId requestId)
    {
        if (route.FrozenPrefix
            .Skip(route.ExecutedStopCount)
            .Any(stop => stop.RequestId == requestId))
        {
            return false;
        }

        var pickupCount = route.MutableSuffix.Count(
            stop => stop.RequestId == requestId
                && stop.Kind == RouteStopKind.Pickup);
        var dropCount = route.MutableSuffix.Count(
            stop => stop.RequestId == requestId
                && stop.Kind == RouteStopKind.DropOff);
        return pickupCount == 1 && dropCount == 1;
    }
}
