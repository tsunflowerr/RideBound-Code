using RideBound.Domain.Common;

namespace RideBound.Domain.Validation;

public sealed record ServiceQualityBreach
{
    public ServiceQualityBreach(
        RequestId requestId,
        string code,
        string dimension,
        long contractualMilliseconds,
        long exogenousMilliseconds)
    {
        var isKnownPair = code == PhysicalViolationCodes.PickupWindow
                && dimension == "latestPickupMs"
            || code == PhysicalViolationCodes.MaxRideTime
                && dimension == "maxRideTimeMs";

        if (!isKnownPair
            || contractualMilliseconds is < 0 or > DomainLimits.MaxCanonicalInteger
            || exogenousMilliseconds is < 0 or > DomainLimits.MaxCanonicalInteger
            || exogenousMilliseconds <= contractualMilliseconds)
        {
            throw new ArgumentException(
                "A service-quality breach requires a known deadline dimension " +
                "and a canonical exogenous value above its contract.");
        }

        RequestId = requestId;
        Code = code;
        Dimension = dimension;
        ContractualMilliseconds = contractualMilliseconds;
        ExogenousMilliseconds = exogenousMilliseconds;
    }

    public RequestId RequestId { get; }

    public string Code { get; }

    public string Dimension { get; }

    public long ContractualMilliseconds { get; }

    public long ExogenousMilliseconds { get; }
}

public sealed class ServiceQualityAllowance
{
    private static readonly IReadOnlyList<ServiceQualityBreach> NoBreaches = [];

    private readonly Dictionary<RequestId, long> _maxRideTimeMs;
    private readonly Dictionary<RequestId, long> _latestPickupMs;

    private ServiceQualityAllowance(IReadOnlyList<ServiceQualityBreach> breaches)
    {
        _maxRideTimeMs = [];
        _latestPickupMs = [];

        foreach (var breach in breaches)
        {
            var target = breach.Code == PhysicalViolationCodes.MaxRideTime
                ? _maxRideTimeMs
                : _latestPickupMs;

            target[breach.RequestId] =
                target.TryGetValue(breach.RequestId, out var existing)
                    ? Math.Min(existing, breach.ExogenousMilliseconds)
                    : breach.ExogenousMilliseconds;
        }

        Breaches = breaches;
        Digest = string.Join(
            ";",
            breaches
                .Select(
                    value => $"{value.RequestId.Value}|{value.Code}|" +
                        $"{value.ExogenousMilliseconds}")
                .Order(StringComparer.Ordinal));
    }

    public static ServiceQualityAllowance Strict { get; } = new(NoBreaches);

    public IReadOnlyList<ServiceQualityBreach> Breaches { get; }

    public string Digest { get; }

    public static ServiceQualityAllowance FromBreaches(
        IEnumerable<ServiceQualityBreach> breaches)
    {
        ArgumentNullException.ThrowIfNull(breaches);

        var ordered = breaches
            .OrderBy(value => value.RequestId.Value, StringComparer.Ordinal)
            .ThenBy(value => value.Code, StringComparer.Ordinal)
            .ToArray();

        return ordered.Length == 0 ? Strict : new ServiceQualityAllowance(ordered);
    }

    public long MaxRideTimeBound(RequestId requestId, long contractualMilliseconds) =>
        _maxRideTimeMs.TryGetValue(requestId, out var relaxed)
            ? Math.Max(contractualMilliseconds, relaxed)
            : contractualMilliseconds;

    public long LatestPickupBound(RequestId requestId, long contractualMilliseconds) =>
        _latestPickupMs.TryGetValue(requestId, out var relaxed)
            ? Math.Max(contractualMilliseconds, relaxed)
            : contractualMilliseconds;
}

public sealed record ServiceQualityProbeResult(
    PhysicalViolationWitness? Witness,
    ServiceQualityAllowance Allowance)
{
    public bool IsSuccess => Witness is null;

    public static ServiceQualityProbeResult Success(
        ServiceQualityAllowance allowance) =>
        new(null, allowance);

    public static ServiceQualityProbeResult Failure(
        PhysicalViolationWitness witness) =>
        new(witness, ServiceQualityAllowance.Strict);
}
