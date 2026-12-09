using RideBound.Application.State;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;
using RideBound.Domain.Validation;
using RideBound.Domain.Vehicles;

namespace RideBound.Algorithms.Candidates;

public sealed partial class InsertionCandidateGenerator
{
    private readonly PhysicalPlanValidator _validator;
    private readonly ForwardSlackProfileCache _slackCache;
    private readonly CandidatePortfolioRetainer _portfolioRetainer;
    private readonly WaitingRiderRelocationBuilder _relocationBuilder;

    public InsertionCandidateGenerator(
        ForwardSlackProfileCache? slackCache = null)
    {
        _validator = new PhysicalPlanValidator();
        _slackCache = slackCache ?? new ForwardSlackProfileCache(
            new ForwardSlackProfileBuilder());
        _portfolioRetainer = new CandidatePortfolioRetainer();
        _relocationBuilder = new WaitingRiderRelocationBuilder();
    }

    public CandidateGenerationResult Generate(
        OnlineState state,
        CandidateGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(options);

        if (state.TravelTimes is null)
        {
            return CandidateGenerationResult.Failure(
                new CandidateGenerationWitness(
                    CandidateGenerationFailureCodes.TravelSnapshotRequired,
                    "Candidate generation requires a travel snapshot."));
        }

        var pendingRequests = state.Run.Requests.Values
            .Where(value => value.Lifecycle == RequestLifecycle.Pending)
            .OrderBy(value => value.LatestPickup.Milliseconds)
            .ThenBy(value => value.ArrivalTime.Milliseconds)
            .ThenBy(value => value.Id.Value, StringComparer.Ordinal)
            .ToArray();

        var requests = pendingRequests
            .Take(options.MaximumNewRequestsPerVehicle)
            .ToArray();
        var vehicleSets = new List<VehicleCandidateSet>();
        var breaches = new List<ExogenousServiceQualityBreach>();

        foreach (var vehicle in state.Run.Vehicles.Values.OrderBy(
                     value => value.Id.Value,
                     StringComparer.Ordinal))
        {
            var generated = GenerateForVehicle(
                state,
                vehicle,
                requests,
                options);

            if (generated.Witness is not null)
            {
                return CandidateGenerationResult.Failure(generated.Witness);
            }

            vehicleSets.Add(generated.Candidates!);
            breaches.AddRange(generated.Breaches);
        }

        IReadOnlyList<RelocationCandidateLoss>? relocationLosses = null;

        if (options.WaitingRiderRelocation is { } relocationOptions)
        {
            var relocated = GenerateRelocations(state, requests, options, relocationOptions);

            for (var index = 0; index < vehicleSets.Count; index++)
            {
                vehicleSets[index] = relocated.MergeInto(vehicleSets[index]);
            }

            relocationLosses = relocated.Losses;
        }

        return CandidateGenerationResult.Success(
            vehicleSets.AsReadOnly(),
            new CandidateGenerationDiagnostics(
                vehicleSets.Select(set => set.Loss!).ToArray(),
                breaches.AsReadOnly(),
                relocationLosses));
    }

    private VehicleGenerationResult GenerateForVehicle(
        OnlineState state,
        VehicleState vehicle,
        IReadOnlyList<RideRequest> pendingRequests,
        CandidateGenerationOptions options)
    {
        var feasibleById =
            new Dictionary<string, InsertionCandidate>(StringComparer.Ordinal);
        var prunedById =
            new Dictionary<string, CandidatePruneWitness>(StringComparer.Ordinal);

        var probe = _validator.ProbeServiceQuality(
            state.Run,
            vehicle.Id,
            state.TravelTimes!,
            state.Run.SimulationTime);

        if (!probe.IsSuccess)
        {
            return VehicleGenerationResult.Failure(
                new CandidateGenerationWitness(
                    CandidateGenerationFailureCodes.ActiveRouteInfeasible,
                    "The active route violates a structural physical constraint: " +
                    $"{probe.Witness!.Code}: {probe.Witness.Message}" +
                    FormatPhysicalDetails(probe.Witness)));
        }

        var serviceQuality = probe.Allowance;
        var breaches = serviceQuality.Breaches
            .Select(
                value => new ExogenousServiceQualityBreach(
                    vehicle.Id,
                    value.RequestId,
                    value.Code,
                    value.Dimension,
                    value.ContractualMilliseconds,
                    value.ExogenousMilliseconds))
            .ToArray();

        var noOpFailure = EvaluateNoOp(
            state,
            vehicle,
            serviceQuality,
            feasibleById,
            prunedById);

        if (noOpFailure is not null)
        {
            return VehicleGenerationResult.Failure(noOpFailure);
        }

        var exploration = ExploreBestFirst(
            state,
            vehicle,
            pendingRequests,
            options,
            ServiceQualityAllowance.Strict,
            feasibleById,
            prunedById);

        var beforeCap = feasibleById.Values.ToArray();

        var rankedCandidates = CandidatePortfolioRetainer.Rank(beforeCap).ToArray();
        var ranked = rankedCandidates.ToList();

        if (ranked.Count > options.MaximumCandidatesPerVehicle)
        {
            var retention = _portfolioRetainer.RetainRanked(
                rankedCandidates,
                options.MaximumCandidatesPerVehicle);
            ranked = retention.Retained.ToList();
        }

        var loss = new VehicleCandidateLoss(exploration.WorkUnits);

        return VehicleGenerationResult.Success(
            new VehicleCandidateSet(
                vehicle.Id,
                ranked
                    .OrderBy(value => value.CandidateId, StringComparer.Ordinal)
                    .ToArray(),
                prunedById.Values
                    .OrderBy(value => value.CandidateId, StringComparer.Ordinal)
                    .ToArray(),
                loss),
            breaches);
    }

    private CandidateGenerationWitness? EvaluateNoOp(
        OnlineState state,
        VehicleState vehicle,
        ServiceQualityAllowance serviceQuality,
        Dictionary<string, InsertionCandidate> feasibleById,
        Dictionary<string, CandidatePruneWitness> prunedById)
    {
        var noOpCandidateId = CandidateIdentity.Create(
            state,
            vehicle.Id,
            vehicle.Route,
            []);
        EvaluateRoute(
            state,
            vehicle,
            vehicle.Route,
            [],
            isNoOp: true,
            serviceQuality,
            feasibleById,
            prunedById);

        if (!feasibleById.TryGetValue(noOpCandidateId, out var noOp)
            || !noOp.IsNoOp)
        {
            prunedById.TryGetValue(noOpCandidateId, out var prune);
            return new CandidateGenerationWitness(
                CandidateGenerationFailureCodes.ActiveRouteInfeasible,
                prune is null
                    ? "The active route could not be retained as the safety " +
                      "no-op candidate."
                    : "The active route could not be retained as the safety " +
                      $"no-op candidate: {prune.Code}: {prune.Message}" +
                      FormatPhysicalDetails(prune.PhysicalWitness));
        }

        return null;
    }

    private static string FormatPhysicalDetails(
        PhysicalViolationWitness? witness) =>
        witness is null
            ? string.Empty
            : $" [vehicleId={witness.VehicleId.Value};" +
              $"requestId={witness.RequestId?.Value ?? "<none>"};" +
              $"stopId={witness.StopId?.Value ?? "<none>"};" +
              $"dimension={witness.Dimension ?? "<none>"};" +
              $"expected={witness.Expected?.ToString() ?? "<none>"};" +
              $"actual={witness.Actual?.ToString() ?? "<none>"}]";

    private ExplorationResult ExploreBestFirst(
        OnlineState state,
        VehicleState vehicle,
        IReadOnlyList<RideRequest> requests,
        CandidateGenerationOptions options,
        ServiceQualityAllowance serviceQuality,
        IDictionary<string, InsertionCandidate> feasibleById,
        IDictionary<string, CandidatePruneWitness> prunedById,
        RelocationRoot? relocationRoot = null)
    {
        var frontier = new PriorityQueue<ExplorationNode, SearchPriority>(
            SearchPriorityComparer.Instance);
        var root = CreateNode(
            requestIndex: 0,
            relocationRoot?.Suffix ?? vehicle.Route.MutableSuffix,
            []);
        var rootIsActiveRoute = relocationRoot is null;
        frontier.Enqueue(
            root,
            CreatePriority(state, vehicle, requests, serviceQuality, root, rootIsActiveRoute));
        var workUnits = 0L;

        while (workUnits < options.MaximumExplorationWorkUnits
            && frontier.TryDequeue(out var node, out _))
        {
            workUnits++;

            if (node.RequestIndex == requests.Count)
            {
                if (node.InsertedRequestIds.Count == 0)
                {
                    continue;
                }

                var routeResult = node.Project(vehicle);

                if (routeResult.IsSuccess)
                {
                    EvaluateRoute(
                        state,
                        vehicle,
                        routeResult.Value!,
                        node.InsertedRequestIds,
                        isNoOp: false,
                        serviceQuality,
                        feasibleById,
                        prunedById,
                        node.SlackLookup,
                        relocationRoot?.Relocation,
                        relocationRoot is null ? null : RelocationRole.Donor);
                }

                continue;
            }

            var children = Expand(node, requests[node.RequestIndex])
                .Select(
                    child => new PrioritizedNode(
                        child,
                        CreatePriority(
                            state,
                            vehicle,
                            requests,
                            serviceQuality,
                            child,
                            rootIsActiveRoute)))
                .ToList();
            children.Sort(
                (left, right) => SearchPriorityComparer.Instance.Compare(
                    left.Priority,
                    right.Priority));

            foreach (var prioritized in children)
            {
                frontier.Enqueue(prioritized.Node, prioritized.Priority);
            }
        }

        return new ExplorationResult(workUnits);
    }

    private static IEnumerable<ExplorationNode> Expand(
        ExplorationNode node,
        RideRequest request)
    {
        yield return CreateNode(
            node.RequestIndex + 1,
            node.Suffix,
            node.InsertedRequestIds);

        // An inserted pickup or drop stop has no service duration (dwell).
        var pickup = new RouteStop(
            CandidateIdentity.CreateStopId(request.Id, RouteStopKind.Pickup),
            request.OriginNodeId,
            RouteStopKind.Pickup,
            request.Id,
            new Duration(0));
        var dropOff = new RouteStop(
            CandidateIdentity.CreateStopId(request.Id, RouteStopKind.DropOff),
            request.DestinationNodeId,
            RouteStopKind.DropOff,
            request.Id,
            new Duration(0));

        var baseStops = node.Suffix;

        var insertedBuffer = new RequestId[node.InsertedRequestIds.Count + 1];

        for (var index = 0; index < node.InsertedRequestIds.Count; index++)
        {
            insertedBuffer[index] = node.InsertedRequestIds[index];
        }

        insertedBuffer[^1] = request.Id;
        var inserted = Array.AsReadOnly(insertedBuffer);

        for (var pickupIndex = 0; pickupIndex <= baseStops.Count; pickupIndex++)
        {
            for (var dropIndex = pickupIndex + 1;
                 dropIndex <= baseStops.Count + 1;
                 dropIndex++)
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

                yield return CreateOwnedNode(
                    node.RequestIndex + 1,
                    withPair,
                    inserted);
            }
        }
    }

    private SearchPriority CreatePriority(
        OnlineState state,
        VehicleState vehicle,
        IReadOnlyList<RideRequest> requests,
        ServiceQualityAllowance serviceQuality,
        ExplorationNode node,
        bool rootIsActiveRoute)
    {
        var remaining = requests.Count - node.RequestIndex;
        var potentialAccepted = node.InsertedRequestIds.Count + remaining;

        var route = node.RequestIndex == 0
                    && rootIsActiveRoute
            ? vehicle.Route
            : node.Project(vehicle).Value;
        long? slack = 0;

        if (route is not null)
        {
            var profile = _slackCache.GetOrBuild(
                state,
                vehicle,
                route,
                state.TravelTimes!,
                state.Run.SimulationTime,
                serviceQuality);
            node.SetSlackLookup(profile);

            if (profile.Result.IsSuccess)
            {
                slack = profile.Result.Profile!
                    .CertifiedDelayAtRouteStartMilliseconds;
            }
        }

        return new SearchPriority(
            -potentialAccepted,
            slack is null ? 0 : 1,
            -(slack ?? 0),
            node);
    }

    private static ExplorationNode CreateNode(
        int requestIndex,
        IEnumerable<RouteStop> suffix,
        IEnumerable<RequestId> insertedRequestIds) =>
        CreateOwnedNode(
            requestIndex,
            suffix.ToArray(),
            Array.AsReadOnly(insertedRequestIds.ToArray()));

    private static ExplorationNode CreateOwnedNode(
        int requestIndex,
        RouteStop[] ownedSuffix,
        IReadOnlyList<RequestId> insertedRequestIds) =>
        new(
            requestIndex,
            Array.AsReadOnly(ownedSuffix),
            insertedRequestIds);

    private static long SaturatingAdd(long left, long right) =>
        left > DomainLimits.MaxCanonicalInteger - right
            ? DomainLimits.MaxCanonicalInteger
            : left + right;

    private void EvaluateRoute(
        OnlineState state,
        VehicleState vehicle,
        RoutePlan route,
        IReadOnlyList<RequestId> insertedRequestIds,
        bool isNoOp,
        ServiceQualityAllowance serviceQuality,
        IDictionary<string, InsertionCandidate> feasibleById,
        IDictionary<string, CandidatePruneWitness> prunedById,
        ForwardSlackCacheLookup? prefetchedProfile = null,
        WaitingRiderRelocation? relocation = null,
        RelocationRole? relocationRole = null)
    {
        var orderedRequests = insertedRequestIds
            .OrderBy(value => value.Value, StringComparer.Ordinal)
            .ToArray();
        var candidateId = CandidateIdentity.Create(
            state,
            vehicle.Id,
            route,
            orderedRequests);

        if (feasibleById.ContainsKey(candidateId)
            || prunedById.ContainsKey(candidateId))
        {
            return;
        }

        var validation = _validator.Validate(
            new PhysicalValidationContext(
                state.Run,
                vehicle.Id,
                route,
                state.TravelTimes!,
                state.Run.SimulationTime,
                serviceQuality,
                relocation));

        if (!validation.IsFeasible)
        {
            prunedById.TryAdd(
                candidateId,
                new CandidatePruneWitness(
                    candidateId,
                    vehicle.Id,
                    orderedRequests,
                    validation.Witness!.Code,
                    validation.Witness.Message,
                    validation.Witness));
            return;
        }

        if (prefetchedProfile is not null
            && !prefetchedProfile.Key.Matches(
                state,
                vehicle,
                route,
                state.TravelTimes!,
                state.Run.SimulationTime,
                serviceQuality))
        {
            throw new InvalidOperationException(
                "A prefetched slack profile must match the exact candidate state and route.");
        }

        var profileLookup = prefetchedProfile ?? _slackCache.GetOrBuild(
                state,
                vehicle,
                route,
                state.TravelTimes!,
                state.Run.SimulationTime,
                serviceQuality);

        if (!profileLookup.Result.IsSuccess)
        {
            prunedById.TryAdd(
                candidateId,
                new CandidatePruneWitness(
                    candidateId,
                    vehicle.Id,
                    orderedRequests,
                    profileLookup.Result.Code!,
                    profileLookup.Result.Message!));
            return;
        }

        var profile = profileLookup.Result.Profile!;
        feasibleById.TryAdd(
            candidateId,
            new InsertionCandidate(
                candidateId,
                vehicle.Id,
                route,
                orderedRequests,
                profile.Schedule,
                isNoOp,
                profile.CertifiedDelayAtRouteStartMilliseconds,
                relocation?.RequestId,
                relocationRole));
    }

    private sealed class ExplorationNode(
        int requestIndex,
        IReadOnlyList<RouteStop> suffix,
        IReadOnlyList<RequestId> insertedRequestIds)
    {
        private string? _stableId;
        private DomainResult<RoutePlan>? _projection;

        public int RequestIndex { get; } = requestIndex;

        public IReadOnlyList<RouteStop> Suffix { get; } = suffix;

        public IReadOnlyList<RequestId> InsertedRequestIds { get; } =
            insertedRequestIds;

        public ForwardSlackCacheLookup? SlackLookup { get; private set; }

        public string StableId => _stableId ??= $"{RequestIndex:D8}:" +
            CandidateIdentity.CreateSearchNodeDigest(
                Suffix.Select(stop => stop.StopId.Value)
                    .Concat(InsertedRequestIds.Select(request => request.Value))
                    .Append("no-repair"),
                Suffix.Count + InsertedRequestIds.Count + 1);

        public DomainResult<RoutePlan> Project(VehicleState vehicle) =>
            _projection ??= vehicle.Route.ReplaceMutableSuffix(Suffix);

        public void SetSlackLookup(ForwardSlackCacheLookup lookup)
        {
            ArgumentNullException.ThrowIfNull(lookup);

            if (SlackLookup is not null && SlackLookup != lookup)
            {
                throw new InvalidOperationException(
                    "A search node cannot be ranked against two slack profiles.");
            }

            SlackLookup = lookup;
        }
    }

    private sealed record PrioritizedNode(
        ExplorationNode Node,
        SearchPriority Priority);

    private readonly record struct SearchPriority(
        int NegativePotentialAcceptedCount,
        int SlackBoundClass,
        long NegativeCertifiedSlack,
        ExplorationNode Node);

    private sealed class SearchPriorityComparer : IComparer<SearchPriority>
    {
        public static SearchPriorityComparer Instance { get; } = new();

        public int Compare(SearchPriority left, SearchPriority right)
        {
            var comparison = left.NegativePotentialAcceptedCount.CompareTo(
                right.NegativePotentialAcceptedCount);
            comparison = comparison != 0
                ? comparison
                : left.SlackBoundClass.CompareTo(right.SlackBoundClass);
            comparison = comparison != 0
                ? comparison
                : left.NegativeCertifiedSlack.CompareTo(
                    right.NegativeCertifiedSlack);
            return comparison != 0
                ? comparison
                : StringComparer.Ordinal.Compare(
                    left.Node.StableId,
                    right.Node.StableId);
        }
    }

    private sealed record ExplorationResult(long WorkUnits);

    private sealed record VehicleGenerationResult(
        VehicleCandidateSet? Candidates,
        CandidateGenerationWitness? Witness,
        IReadOnlyList<ExogenousServiceQualityBreach> Breaches)
    {
        public static VehicleGenerationResult Success(
            VehicleCandidateSet candidates,
            IReadOnlyList<ExogenousServiceQualityBreach> breaches) =>
            new(candidates, null, breaches);

        public static VehicleGenerationResult Failure(
            CandidateGenerationWitness witness) =>
            new(null, witness, []);
    }
}
