namespace RideBound.Contracts.Protocol;

public enum ProtocolVersionCompatibilityStatus
{
    Compatible,
    UnsupportedMajor,
    UnsupportedMinor,
}

public sealed record ProtocolVersionCompatibilityResult(
    ProtocolVersionCompatibilityStatus Status)
{
    public bool IsCompatible => Status == ProtocolVersionCompatibilityStatus.Compatible;
}

public static class ProtocolVersionCompatibility
{
    public static ProtocolVersionCompatibilityResult Evaluate(
        ProtocolVersion senderVersion)
    {
        ArgumentNullException.ThrowIfNull(senderVersion);
        var receiverVersion = ProtocolVersion.Current;

        if (senderVersion.Major != receiverVersion.Major)
        {
            return new ProtocolVersionCompatibilityResult(
                ProtocolVersionCompatibilityStatus.UnsupportedMajor);
        }

        if (senderVersion.Minor > receiverVersion.Minor)
        {
            return new ProtocolVersionCompatibilityResult(
                ProtocolVersionCompatibilityStatus.UnsupportedMinor);
        }

        return new ProtocolVersionCompatibilityResult(
            ProtocolVersionCompatibilityStatus.Compatible);
    }
}
