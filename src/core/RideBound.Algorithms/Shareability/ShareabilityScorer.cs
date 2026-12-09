namespace RideBound.Algorithms.Shareability;

// Một điểm dừng trên tuyến: nút, đón hay trả, giờ phục vụ dự kiến, thời gian dư và số khách.
public sealed record ShareabilityStop(int Node, bool IsPickup, double ProjectedTime, double Headroom, int Party);

// Cạnh xe đang chạy: nút đầu cạnh và phần đã đi (phần nghìn).
public sealed record ShareabilityArc(int From, int Permille);

// Bối cảnh chấm điểm: xe và tuyến của xe lúc khách được báo giờ lần đầu.
public sealed record ShareabilityContext(
    double EvaluationTime,
    int Bin,
    int StartNode,
    double StartTime,
    ShareabilityArc? Arc,
    int InitialLoad,
    int Capacity,
    IReadOnlyList<ShareabilityStop> Stops,
    int PickupIndex,
    int DropIndex,
    double Dwell);

// Tham số của lượt chạy: hệ số thời gian, bảng đổi nút, khung đón, bước lấy mẫu, cường độ nhu cầu theo vùng.
public sealed record ShareabilityCell(
    double Kappa,
    IReadOnlyList<double> Factors,
    IReadOnlyList<int> GlobalOf,
    double PickupWindow,
    double StrideMilliseconds,
    ZoneDemandRates Rates,
    bool Oracle);

// Điểm S = phần lúc chờ S^w + phần lúc đi xe S^d, kèm số mốc thời gian đã cộng.
public sealed record ShareabilityScore(
    double Score,
    double Waiting,
    double Driving,
    int Instants,
    int PickupMainNode,
    int DropMainNode,
    int MainNodes,
    int ArcInstants);

// Tính điểm khả năng đi chung S_r của một khách (Elmi và cộng sự 2026), từng phép tính giống src/datagen/sscore.js.
public sealed class ShareabilityScorer
{
    public const double IntervalMilliseconds = ZoneDemandRates.DefaultIntervalMilliseconds;

    private readonly ShareabilityNetwork network;
    private readonly ShareabilityCell cell;

    public ShareabilityScorer(ShareabilityNetwork network, ShareabilityCell cell)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(cell);
        ArgumentNullException.ThrowIfNull(cell.Factors);
        ArgumentNullException.ThrowIfNull(cell.GlobalOf);
        ArgumentNullException.ThrowIfNull(cell.Rates);

        if (cell.Factors.Count == 0)
        {
            throw new ArgumentException("A cell needs at least one bin factor.", nameof(cell));
        }

        foreach (var node in cell.GlobalOf)
        {
            if ((uint)node >= (uint)network.NodeCount)
            {
                throw new ArgumentException("A local node maps outside the network.", nameof(cell));
            }
        }

        this.network = network;
        this.cell = cell;
    }

    // Số nguyên d lớn nhất để g*d (tính bằng số thực) không vượt h; -1 nếu không có, vô cực nếu h vô cực.
    internal static double DMaxMul(double g, double h)
    {
        if (double.IsPositiveInfinity(h))
        {
            return double.PositiveInfinity;
        }

        if (!(h >= 0))
        {
            return -1;
        }

        var d = Math.Floor(h / g);
        if (d > 1e7)
        {
            return double.PositiveInfinity;
        }

        while (g * (d + 1) <= h)
        {
            d++;
        }

        while (d >= 0 && g * d > h)
        {
            d--;
        }

        return d;
    }

    // Số nguyên d lớn nhất để rem + g*d (tính bằng số thực) không vượt omega; -1 nếu không có.
    internal static double DMaxAdd(double g, double remaining, double omega)
    {
        if (!(remaining <= omega))
        {
            return -1;
        }

        var d = Math.Floor((omega - remaining) / g);
        if (d > 1e7)
        {
            return double.PositiveInfinity;
        }

        while (remaining + g * (d + 1) <= omega)
        {
            d++;
        }

        while (d >= 0 && remaining + g * d > omega)
        {
            d--;
        }

        return d;
    }

    // Bốn bước: tìm nút chính, dựng vùng Shadow từng đoạn, cộng điểm trên cạnh đang chạy, rồi trên các đoạn tới điểm trả.
    public ShareabilityScore Score(ShareabilityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Stops);

        var m = context.Stops.Count;
        if (context.Bin < 0)
        {
            throw new ArgumentException("Negative bin.", nameof(context));
        }

        if ((uint)context.PickupIndex >= (uint)m || (uint)context.DropIndex >= (uint)m)
        {
            throw new ArgumentException("Target stops are not on the route.", nameof(context));
        }

        // Thời gian chạy (ms) ứng với mỗi giây chạy tự do trong khung giờ này.
        var g = cell.Kappa * cell.Factors[Math.Min(context.Bin, cell.Factors.Count - 1)] * 1000;
        var main = FindMainNodes(context, cell.GlobalOf);
        CheckTimes(main, context.EvaluationTime);
        var shadow = new RouteShadow(network, cell, context, main, g);
        var integral = new Integral(context.EvaluationTime);
        var arcInstants = context.Arc is null ? 0 : IntegrateArc(context, main, shadow, integral);
        IntegrateSections(main, shadow, integral);

        var (mainNode, _, departure, _, kP, kK) = main;
        if (Math.Abs(integral.WeightSum - (departure[kK] - context.EvaluationTime)) > 1e-6)
        {
            throw new InvalidOperationException("The instant weights do not add up to drop - evaluation time.");
        }

        return new ShareabilityScore(
            integral.WaitingSum + integral.DrivingSum,
            integral.WaitingSum,
            integral.DrivingSum,
            integral.Instants,
            kP,
            kK,
            mainNode.Count,
            arcInstants);
    }

    // Các nút chính của tuyến với giờ đến, giờ đi; kP và kK là nút chính của điểm đón và điểm trả khách đang xét.
    private sealed record MainNodes(
        List<int> Node,
        List<double> Arrival,
        List<double> Departure,
        List<int> FirstStop,
        int PickupMain,
        int DropMain);

    // Nút chính: vị trí xuất phát của xe rồi các điểm dừng; các điểm dừng liền nhau tại cùng một nút được gộp.
    private static MainNodes FindMainNodes(ShareabilityContext context, IReadOnlyList<int> globalOf)
    {
        var stops = context.Stops;
        var m = stops.Count;
        var mainNode = new List<int> { globalOf[context.StartNode] };
        var arrival = new List<double> { context.StartTime };
        var departure = new List<double> { context.StartTime };
        var firstStop = new List<int> { -1 };
        var mainOf = new int[m];
        for (var q = 0; q < m; q++)
        {
            var stop = stops[q];
            var node = globalOf[stop.Node];
            var last = mainNode.Count - 1;
            if (node == mainNode[last])
            {
                if (firstStop[last] < 0)
                {
                    firstStop[last] = q;
                }

                departure[last] = stop.ProjectedTime + context.Dwell;
            }
            else
            {
                mainNode.Add(node);
                arrival.Add(stop.ProjectedTime);
                departure.Add(stop.ProjectedTime + context.Dwell);
                firstStop.Add(q);
            }

            mainOf[q] = mainNode.Count - 1;
        }

        var kP = mainOf[context.PickupIndex];
        var kK = mainOf[context.DropIndex];
        if (!(kK >= 1) || kP > kK)
        {
            throw new InvalidOperationException($"Bad target main nodes kP {kP} kK {kK}.");
        }

        return new MainNodes(mainNode, arrival, departure, firstStop, kP, kK);
    }

    // Kiểm tra: xe rời điểm xuất phát không sớm hơn lúc chấm điểm, và giờ tại các nút chính không giảm.
    private static void CheckTimes(MainNodes main, double evaluationTime)
    {
        var (_, arrival, departure, _, _, kK) = main;
        if (!(departure[0] >= evaluationTime))
        {
            throw new InvalidOperationException("Start time before the evaluation time.");
        }

        for (var k = 1; k <= kK; k++)
        {
            if (!(arrival[k] >= departure[k - 1]) || !(departure[k] >= arrival[k]))
            {
                throw new InvalidOperationException("Main-node times decrease.");
            }
        }
    }

    // Các đoạn tuyến tới điểm trả khách: thời gian dư, số khách trên xe, vùng elip từng đoạn; từ đó tính S(t).
    private sealed class RouteShadow
    {
        private readonly int n;
        private readonly ushort[] d;
        private readonly ushort[] dt;
        private readonly int[] zoneIndex;
        private readonly int zones;
        private readonly double g;
        private readonly double omega;
        private readonly int kK;
        private readonly List<int> mainNode;
        private readonly List<double> departure;
        private readonly int[] load;
        private readonly int capacity;
        private readonly double dPickup;
        private readonly double[] dMaxSection;
        private readonly byte[][] masks;
        private readonly int[][] lists;
        private readonly int[] maxSection;
        private readonly int[][] unionCount;
        private readonly ZoneDemandRates rates;
        private readonly double interval;
        private readonly bool oracle;
        private readonly ZoneWeights? causalWeights;
        private readonly int[] pickupCount;
        private readonly int[] dropCount;

        public RouteShadow(
            ShareabilityNetwork network,
            ShareabilityCell cell,
            ShareabilityContext context,
            MainNodes main,
            double g)
        {
            n = network.NodeCount;
            d = network.D;
            dt = network.DT;
            zoneIndex = network.ZoneIndex;
            zones = network.ZoneCount;
            this.g = g;
            omega = cell.PickupWindow;
            kK = main.DropMain;
            mainNode = main.Node;
            departure = main.Departure;

            var headroom = SectionHeadroom(context.Stops, main.FirstStop, kK);
            load = SectionLoads(context.Stops, context.InitialLoad, main.FirstStop, kK);
            capacity = context.Capacity;
            dPickup = DMaxMul(g, omega);
            dMaxSection = new double[kK + 2];

            // Vùng elip R_k của cả đoạn (mặt nạ và danh sách nút).
            masks = new byte[kK + 2][];
            lists = new int[kK + 2][];
            lists[kK + 1] = [];
            var scratch = new int[n];
            for (var k = 1; k <= kK; k++)
            {
                dMaxSection[k] = DMaxMul(g, headroom[k]);
                (masks[k], lists[k]) = Ellipse(mainNode[k - 1], mainNode[k], dMaxSection[k], scratch);
            }

            // Đoạn 0: elip của cả cạnh a0 -> M[0] khi xe đang ở giữa cạnh.
            var arc = context.Arc;
            if (arc is not null)
            {
                var a0 = cell.GlobalOf[arc.From];
                if (arc.Permille is < 1 or > 999)
                {
                    throw new ArgumentException("The arc progress must be 1..999 permille.", nameof(context));
                }

                if (a0 == mainNode[0])
                {
                    throw new InvalidOperationException("The arc start equals the arc end.");
                }

                dMaxSection[0] = DMaxMul(g, headroom[0]);
                (masks[0], lists[0]) = Ellipse(a0, mainNode[0], dMaxSection[0], scratch);
            }

            maxSection = LargestSections();
            unionCount = SuffixUnionCounts();

            // Dùng đúng độ dài khoảng đã dùng khi đếm nhu cầu (600 s, như bản mô phỏng đối chiếu).
            rates = cell.Rates;
            interval = rates.IntervalMilliseconds;
            oracle = cell.Oracle;
            causalWeights = oracle ? null : rates.Causal((long)Math.Floor(context.EvaluationTime / interval));
            pickupCount = new int[zones];
            dropCount = new int[zones];
        }

        // Xe ở nút chính M[k] sau khi phục vụ (k < kK): sigma1 = đoạn k+1, sigma2 = đoạn k+2.
        public double AtMain(int k, double t)
        {
            var w = WeightsAt(t);
            if (k >= kK || load[k + 1] >= capacity)
            {
                return 0;
            }

            var rowX = mainNode[k] * n;
            var first = lists[k + 1];
            var hasSecond = k + 2 <= kK;
            var d2 = -1.0;
            var rowX2 = 0;
            byte[]? secondMask = null;
            if (hasSecond)
            {
                d2 = DMaxAdd(g, departure[k + 1] - t, omega);
                rowX2 = mainNode[k + 1] * n;
                secondMask = masks[k + 2];
            }

            Array.Clear(pickupCount);
            foreach (var node in first)
            {
                if (d[rowX + node] <= dPickup
                    && !(hasSecond && secondMask![node] == 1 && d[rowX2 + node] <= d2))
                {
                    pickupCount[zoneIndex[node]]++;
                }
            }

            if (hasSecond && d2 >= 0)
            {
                foreach (var node in lists[k + 2])
                {
                    if (d[rowX2 + node] <= d2)
                    {
                        pickupCount[zoneIndex[node]]++;
                    }
                }
            }

            Array.Copy(unionCount[k + 1], dropCount, zones);
            return ZoneSum(w.Origin, pickupCount) + ZoneSum(w.Destination, dropCount);
        }

        // Xe ở nút trung gian x của đoạn k: sigma1 = (x -> M[k]) với H[k], sigma2 = đoạn k+1.
        public double AtIntermediate(int k, int x, double t)
        {
            var w = WeightsAt(t);
            if (load[k] >= capacity)
            {
                return 0;
            }

            var b = mainNode[k];
            var rowX = x * n;
            var rowB = b * n;
            int dxb = d[rowX + b];
            var dm = dMaxSection[k];
            var hasSecond = k + 1 <= kK;
            var d2 = -1.0;
            byte[]? secondMask = null;
            if (hasSecond)
            {
                d2 = DMaxAdd(g, departure[k] - t, omega);
                secondMask = masks[k + 1];
            }

            Array.Clear(pickupCount);
            Array.Copy(unionCount[k + 1], dropCount, zones);
            foreach (var node in lists[k])
            {
                int dxn = d[rowX + node];
                if (dxn + dt[rowB + node] - dxb <= dm)
                {
                    if (maxSection[node] == k)
                    {
                        dropCount[zoneIndex[node]]++;
                    }

                    if (dxn <= dPickup
                        && !(hasSecond && secondMask![node] == 1 && d[rowB + node] <= d2))
                    {
                        pickupCount[zoneIndex[node]]++;
                    }
                }
            }

            if (hasSecond && d2 >= 0)
            {
                foreach (var node in lists[k + 1])
                {
                    if (d[rowB + node] <= d2)
                    {
                        pickupCount[zoneIndex[node]]++;
                    }
                }
            }

            return ZoneSum(w.Origin, pickupCount) + ZoneSum(w.Destination, dropCount);
        }

        // Thời gian dư H[k] của đoạn: nhỏ nhất trong thời gian dư các điểm dừng từ nút chính k trở đi.
        private static double[] SectionHeadroom(IReadOnlyList<ShareabilityStop> stops, List<int> firstStop, int kK)
        {
            var m = stops.Count;
            var suffix = new double[m + 1];
            suffix[m] = double.PositiveInfinity;
            for (var q = m - 1; q >= 0; q--)
            {
                suffix[q] = Math.Min(stops[q].Headroom, suffix[q + 1]);
            }

            var headroom = new double[kK + 2];
            headroom[0] = suffix[0];
            for (var k = 1; k <= kK; k++)
            {
                headroom[k] = suffix[firstStop[k]];
            }

            return headroom;
        }

        // Số khách trên xe ở đoạn k, sau khi phục vụ mọi điểm dừng trước nút chính k.
        private static int[] SectionLoads(
            IReadOnlyList<ShareabilityStop> stops, int initialLoad, List<int> firstStop, int kK)
        {
            var load = new int[kK + 2];
            var running = initialLoad;
            load[0] = running;
            for (int k = 1, q = 0; k <= kK; k++)
            {
                for (; q < firstStop[k]; q++)
                {
                    running += stops[q].IsPickup ? stops[q].Party : -stops[q].Party;
                }

                load[k] = running;
            }

            return load;
        }

        // Elip của đoạn a -> b: các nút mà quãng đi vòng D[a][nút] + D[nút][b] - D[a][b] không quá dm.
        private (byte[] Mask, int[] Nodes) Ellipse(int a, int b, double dm, int[] scratch)
        {
            var rowA = a * n;
            var rowB = b * n;
            int dab = d[rowA + b];
            var mask = new byte[n];
            var count = 0;
            for (var node = 0; node < n; node++)
            {
                if (d[rowA + node] + dt[rowB + node] - dab <= dm)
                {
                    mask[node] = 1;
                    scratch[count++] = node;
                }
            }

            return (mask, scratch[..count]);
        }

        // largest[nút] = đoạn có chỉ số lớn nhất chứa nút đó.
        private int[] LargestSections()
        {
            var largest = new int[n];
            for (var k = 1; k <= kK; k++)
            {
                foreach (var node in lists[k])
                {
                    largest[node] = k;
                }
            }

            return largest;
        }

        // Số nút theo vùng của hợp U[k] = các đoạn k..kK (U[kK + 1] rỗng).
        private int[][] SuffixUnionCounts()
        {
            var inUnion = new bool[n];
            var counts = new int[kK + 2][];
            counts[kK + 1] = new int[zones];
            var runningCount = new int[zones];
            for (var k = kK; k >= 1; k--)
            {
                foreach (var node in lists[k])
                {
                    if (!inUnion[node])
                    {
                        inUnion[node] = true;
                        runningCount[zoneIndex[node]]++;
                    }
                }

                counts[k] = (int[])runningCount.Clone();
            }

            return counts;
        }

        // Trọng số vùng tại t: trọng số nhân quả của lúc chấm điểm, hoặc trọng số biết trước của khoảng chứa t.
        private ZoneWeights WeightsAt(double t) =>
            oracle ? rates.Oracle((long)Math.Floor(t / interval)) : causalWeights!;

        // Tổng theo vùng: trọng số của vùng nhân số nút của vùng đó.
        private static double ZoneSum(IReadOnlyList<double> weights, int[] counts)
        {
            var sum = 0.0;
            for (var z = 0; z < counts.Length; z++)
            {
                if (counts[z] != 0)
                {
                    sum += weights[z] * counts[z];
                }
            }

            return sum;
        }
    }

    // Cộng dồn S(t) qua các mốc: mỗi mốc cộng S(t) * (t - mốc trước) / 1000 vào phần chờ hoặc phần đi xe.
    private sealed class Integral
    {
        public Integral(double evaluationTime)
        {
            Previous = evaluationTime;
        }

        public double WaitingSum { get; private set; }

        public double DrivingSum { get; private set; }

        public double Previous { get; private set; }

        public int Instants { get; private set; }

        public double WeightSum { get; private set; }

        public void Add(double value, double t, bool waiting)
        {
            var dtInstant = t - Previous;
            var contribution = value * dtInstant / 1000;
            if (waiting)
            {
                WaitingSum += contribution;
            }
            else
            {
                DrivingSum += contribution;
            }

            WeightSum += dtInstant;
            Previous = t;
            Instants++;
        }
    }

    // Các mốc tại những nút của cạnh đang chạy mà xe chưa qua (đoạn 0); trả về số mốc.
    private int IntegrateArc(ShareabilityContext context, MainNodes main, RouteShadow shadow, Integral integral)
    {
        var (mainNode, arrival, _, _, _, _) = main;
        var arc = context.Arc!;
        var n = network.NodeCount;
        var d = network.D;
        var stride = cell.StrideMilliseconds;
        var a0 = cell.GlobalOf[arc.From];
        var arcInstants = 0;

        var b0 = mainNode[0];
        var path = network.PathOf(a0, b0);
        int dab = d[a0 * n + b0];
        var permille = arc.Permille;
        var span = arrival[0] - context.EvaluationTime;
        if (path[0] != a0 || path[^1] != b0)
        {
            throw new InvalidOperationException("Path ends.");
        }

        var kept = integral.Previous;
        for (var j = 1; j < path.Length - 1; j++)
        {
            // > 0 đúng khi nút path[j] nằm phía trước vị trí của xe trên cạnh (vượt quá permille / 1000).
            var numerator = 1000 * d[a0 * n + path[j]] - permille * dab;
            if (numerator <= 0)
            {
                continue;
            }

            var t = context.EvaluationTime + span * numerator / ((1000 - permille) * dab);
            if (stride != 0 && t - kept < stride)
            {
                continue;
            }

            integral.Add(shadow.AtIntermediate(0, path[j], t), t, true);
            kept = t;
            arcInstants++;
        }

        return arcInstants;
    }

    // Các mốc tại M[0], rồi tại nút trung gian và nút cuối của đoạn 1..kK; mốc tới nút đón kP tính vào phần chờ.
    private void IntegrateSections(MainNodes main, RouteShadow shadow, Integral integral)
    {
        var (mainNode, arrival, departure, _, kP, kK) = main;
        var n = network.NodeCount;
        var d = network.D;
        var stride = cell.StrideMilliseconds;

        integral.Add(shadow.AtMain(0, departure[0]), departure[0], 0 <= kP);
        for (var k = 1; k <= kK; k++)
        {
            var a = mainNode[k - 1];
            var b = mainNode[k];
            var path = network.PathOf(a, b);
            int dab = d[a * n + b];
            if (path[0] != a || path[^1] != b)
            {
                throw new InvalidOperationException("Path ends.");
            }

            var kept = integral.Previous;
            for (var j = 1; j < path.Length - 1; j++)
            {
                var t = departure[k - 1] + (arrival[k] - departure[k - 1]) * d[a * n + path[j]] / dab;
                if (stride != 0 && t - kept < stride)
                {
                    continue;
                }

                integral.Add(shadow.AtIntermediate(k, path[j], t), t, k <= kP);
                kept = t;
            }

            integral.Add(shadow.AtMain(k, departure[k]), departure[k], k <= kP);
        }
    }
}
