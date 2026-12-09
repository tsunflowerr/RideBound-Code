namespace RideBound.Domain.Commitments;

public enum CommitmentDimension
{
    PickupEtaTotalMs,
    DropEtaTotalMs,
    VehicleSwitchCount,
    PickupStopSwitchCount,
    DropStopSwitchCount,
}

public static class CommitmentDimensionVocabulary
{
    public static IReadOnlyList<CommitmentDimension> Ordered { get; } =
        Array.AsReadOnly(
        [
            CommitmentDimension.PickupEtaTotalMs,
            CommitmentDimension.DropEtaTotalMs,
            CommitmentDimension.VehicleSwitchCount,
            CommitmentDimension.PickupStopSwitchCount,
            CommitmentDimension.DropStopSwitchCount,
        ]);

    public static string ToProtocolValue(CommitmentDimension dimension) =>
        dimension switch
        {
            CommitmentDimension.PickupEtaTotalMs =>
                "pickup_eta_total_ms",
            CommitmentDimension.DropEtaTotalMs =>
                "drop_eta_total_ms",
            CommitmentDimension.VehicleSwitchCount =>
                "vehicle_switch_count",
            CommitmentDimension.PickupStopSwitchCount =>
                "pickup_stop_switch_count",
            CommitmentDimension.DropStopSwitchCount =>
                "drop_stop_switch_count",
            _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
        };
}
