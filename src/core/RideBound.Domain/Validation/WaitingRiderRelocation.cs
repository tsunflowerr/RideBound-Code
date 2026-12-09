using RideBound.Domain.Common;
using RideBound.Domain.Requests;

namespace RideBound.Domain.Validation;

public sealed record WaitingRiderRelocation(
    RequestId RequestId,
    VehicleId DonorVehicleId,
    VehicleId ReceiverVehicleId)
{
    public static WaitingRiderRelocation? FromChange(RideRequest current, RideRequest proposed)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(proposed);

        return current.Lifecycle == RequestLifecycle.WaitingPickup
            && current.AssignedVehicleId is VehicleId donor
            && proposed.AssignedVehicleId is VehicleId receiver
            && donor != receiver
            && current.ReassignWaiting(receiver).Value == proposed
                ? new WaitingRiderRelocation(current.Id, donor, receiver)
                : null;
    }
}
