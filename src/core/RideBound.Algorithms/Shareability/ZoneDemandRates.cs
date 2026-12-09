namespace RideBound.Algorithms.Shareability;

// Trọng số vùng lambda_z / |N_z| cho điểm đón và điểm trả, đánh số theo vùng.
public sealed record ZoneWeights(IReadOnlyList<double> Origin, IReadOnlyList<double> Destination);

// Cường độ nhu cầu theo vùng (yêu cầu/giây): ước lượng ban đầu từ giờ trước, rồi làm trơn theo từng khoảng.
public sealed class ZoneDemandRates
{
    public const double DefaultIntervalMilliseconds = 600_000;

    private readonly int zoneCount;
    private readonly int[] zoneSize;
    private readonly double alpha;
    private readonly double intervalSeconds;
    private readonly double[][] observedOrigin;
    private readonly double[][] observedDestination;
    private readonly double[] zero;
    private readonly List<double[]> hatOrigin;
    private readonly List<double[]> hatDestination;
    private readonly Dictionary<long, ZoneWeights> causal = new();
    private readonly Dictionary<long, ZoneWeights> oracle = new();

    private ZoneDemandRates(
        int zoneCount,
        int[] zoneSize,
        double alpha,
        double intervalMilliseconds,
        double[][] observedOrigin,
        double[][] observedDestination,
        double[] priorOrigin,
        double[] priorDestination,
        int originFallbacks,
        int destinationFallbacks)
    {
        this.zoneCount = zoneCount;
        this.zoneSize = zoneSize;
        this.alpha = alpha;
        IntervalMilliseconds = intervalMilliseconds;
        intervalSeconds = intervalMilliseconds / 1000;
        this.observedOrigin = observedOrigin;
        this.observedDestination = observedDestination;
        zero = new double[zoneCount];
        hatOrigin = [priorOrigin];
        hatDestination = [priorDestination];
        OriginFallbacks = originFallbacks;
        DestinationFallbacks = destinationFallbacks;
    }

    public double IntervalMilliseconds { get; }

    // Bằng 1 khi giờ trước không có điểm đón nào và phải chia đều theo số nút.
    public int OriginFallbacks { get; }

    // Như trên, cho điểm trả.
    public int DestinationFallbacks { get; }

    // Đếm số yêu cầu theo từng khoảng và từng vùng, rồi tạo ước lượng ban đầu cho điểm đón và điểm trả.
    public static ZoneDemandRates Create(
        ShareabilityNetwork network,
        IReadOnlyList<double> arrivals,
        IReadOnlyList<int> originZones,
        IReadOnlyList<int> destinationZones,
        IReadOnlyList<double> priorOrigin,
        IReadOnlyList<double> priorDestination,
        double phi,
        double alpha,
        double sampled,
        double intervalMilliseconds = DefaultIntervalMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(arrivals);
        ArgumentNullException.ThrowIfNull(originZones);
        ArgumentNullException.ThrowIfNull(destinationZones);
        ArgumentNullException.ThrowIfNull(priorOrigin);
        ArgumentNullException.ThrowIfNull(priorDestination);

        if (!(alpha >= 0 && alpha <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(alpha), "alpha must be in [0, 1].");
        }

        if (arrivals.Count != originZones.Count || originZones.Count != destinationZones.Count)
        {
            throw new ArgumentException("One arrival, origin zone and destination zone per request.");
        }

        var zones = network.ZoneCount;
        if (priorOrigin.Count != zones || priorDestination.Count != zones)
        {
            throw new ArgumentException("One prior count per zone.");
        }

        var maximum = double.NegativeInfinity;
        foreach (var arrival in arrivals)
        {
            maximum = Math.Max(maximum, arrival);
        }

        var intervals = arrivals.Count > 0
            ? checked((int)Math.Floor(maximum / intervalMilliseconds) + 1)
            : 1;
        var observedOrigin = new double[intervals][];
        var observedDestination = new double[intervals][];
        for (var i = 0; i < intervals; i++)
        {
            observedOrigin[i] = new double[zones];
            observedDestination[i] = new double[zones];
        }

        for (var k = 0; k < arrivals.Count; k++)
        {
            var interval = Math.Floor(arrivals[k] / intervalMilliseconds);
            if (interval < 0)
            {
                throw new ArgumentException("Arrivals must not be negative.", nameof(arrivals));
            }

            observedOrigin[(int)interval][originZones[k]]++;
            observedDestination[(int)interval][destinationZones[k]]++;
        }

        var sizes = network.ZoneSizes.ToArray();
        var (originPrior, originFallback) = Prior(priorOrigin, phi, sampled, sizes, network.NodeCount);
        var (destinationPrior, destinationFallback) =
            Prior(priorDestination, phi, sampled, sizes, network.NodeCount);
        return new ZoneDemandRates(
            zones,
            sizes,
            alpha,
            intervalMilliseconds,
            observedOrigin,
            observedDestination,
            originPrior,
            destinationPrior,
            originFallback,
            destinationFallback);
    }

    // Trọng số nhân quả của khoảng i: lambda^i[z] / |N_z|, chỉ dùng số liệu các khoảng trước i.
    public ZoneWeights Causal(long interval)
    {
        if (interval < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Negative interval.");
        }

        if (!causal.TryGetValue(interval, out var weights))
        {
            weights = new ZoneWeights(
                PerZone(Hat(hatOrigin, observedOrigin, interval)),
                PerZone(Hat(hatDestination, observedDestination, interval)));
            causal[interval] = weights;
        }

        return weights;
    }

    // Trọng số biết trước của khoảng i, chỉ để chẩn đoán: obs^i[z] / (I/1000) / |N_z|.
    public ZoneWeights Oracle(long interval)
    {
        if (!oracle.TryGetValue(interval, out var weights))
        {
            var origin = new double[zoneCount];
            var destination = new double[zoneCount];
            var observedO = Observed(observedOrigin, interval);
            var observedD = Observed(observedDestination, interval);
            for (var z = 0; z < zoneCount; z++)
            {
                origin[z] = observedO[z] / intervalSeconds;
                destination[z] = observedD[z] / intervalSeconds;
            }

            weights = new ZoneWeights(PerZone(origin), PerZone(destination));
            oracle[interval] = weights;
        }

        return weights;
    }

    // Ước lượng ban đầu: phi * số yêu cầu giờ trước / 3600; giờ trước trống thì chia đều theo số nút.
    private static (double[] Prior, int Fallback) Prior(
        IReadOnlyList<double> counts,
        double phi,
        double sampled,
        int[] zoneSize,
        int nodeCount)
    {
        var output = new double[counts.Count];
        var total = 0.0;
        for (var z = 0; z < counts.Count; z++)
        {
            total += counts[z];
        }

        if (total > 0)
        {
            for (var z = 0; z < counts.Count; z++)
            {
                output[z] = phi * counts[z] / 3600;
            }

            return (output, 0);
        }

        for (var z = 0; z < counts.Count; z++)
        {
            output[z] = sampled / 7200 * zoneSize[z] / nodeCount;
        }

        return (output, 1);
    }

    // Số yêu cầu quan sát được trong khoảng; sau khoảng cuối cùng có số liệu thì bằng 0.
    private double[] Observed(double[][] observed, long interval) =>
        interval >= 0 && interval < observed.Length ? observed[interval] : zero;

    // Làm trơn: lambda^i = alpha * số quan sát khoảng i-1 / (I/1000) + (1 - alpha) * lambda^(i-1).
    private double[] Hat(List<double[]> hat, double[][] observed, long interval)
    {
        while (hat.Count <= interval)
        {
            var j = hat.Count;
            var previous = hat[j - 1];
            var observation = Observed(observed, j - 1);
            var current = new double[zoneCount];
            for (var z = 0; z < zoneCount; z++)
            {
                current[z] = alpha * observation[z] / intervalSeconds + (1 - alpha) * previous[z];
            }

            hat.Add(current);
        }

        return hat[(int)interval];
    }

    // Chia cường độ của mỗi vùng cho số nút trong vùng đó.
    private double[] PerZone(double[] lambda)
    {
        var weights = new double[zoneCount];
        for (var z = 0; z < zoneCount; z++)
        {
            weights[z] = lambda[z] / zoneSize[z];
        }

        return weights;
    }
}
