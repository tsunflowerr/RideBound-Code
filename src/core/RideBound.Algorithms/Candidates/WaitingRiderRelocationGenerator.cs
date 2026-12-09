using RideBound.Application.State;
using RideBound.Domain.Common;
using RideBound.Domain.Requests;
using RideBound.Domain.Routes;
using RideBound.Domain.Validation;

namespace RideBound.Algorithms.Candidates;

public sealed partial class InsertionCandidateGenerator
{
    private RelocationGenerationResult GenerateRelocations(
        OnlineState state,
        IReadOnlyList<RideRequest> requests,
        CandidateGenerationOptions options,
        WaitingRiderRelocationGenerationOptions relocationOptions)
    {
        var result = new RelocationGenerationResult();

        foreach (var donor in state.Run.Vehicles.Values.OrderBy(
                     value => value.Id.Value,
                     StringComparer.Ordinal))
        {
            var seeds = _relocationBuilder.Eligible(state, donor);

            if (seeds.Count == 0)
            {
                continue;
            }

            var work = 0L;

            foreach (var seed in seeds)
            {
                var targets = _relocationBuilder.Targets(
                    state,
                    donor,
                    seed.Request,
                    relocationOptions.MaximumTargetVehicles);

                if (targets.Count == 0)
                {
                    continue;
                }

                var donorContext = new WaitingRiderRelocation(
                    seed.Request.Id,
                    donor.Id,
                    targets[0].Id);
                var donorFeasible =
                    new Dictionary<string, InsertionCandidate>(StringComparer.Ordinal);
                var donorPruned =
                    new Dictionary<string, CandidatePruneWitness>(StringComparer.Ordinal);
                var donorOnly = donor.Route.ReplaceMutableSuffix(seed.DonorSuffix);
                work = SaturatingAdd(work, 1);

                if (donorOnly.IsSuccess)
                {
                    EvaluateRoute(
                        state,
                        donor,
                        donorOnly.Value!,
                        [],
                        isNoOp: false,
                        ServiceQualityAllowance.Strict,
                        donorFeasible,
                        donorPruned,
                        relocation: donorContext,
                        relocationRole: RelocationRole.Donor);
                }

                if (donorFeasible.Count == 0)
                {
                    continue;
                }

                var receiverFeasible =
                    new Dictionary<string, InsertionCandidate>(StringComparer.Ordinal);
                var receiverPruned =
                    new Dictionary<string, CandidatePruneWitness>(StringComparer.Ordinal);

                foreach (var receiver in targets)
                {
                    var receiverContext = new WaitingRiderRelocation(
                        seed.Request.Id,
                        donor.Id,
                        receiver.Id);

                    foreach (var route in WaitingRiderRelocationBuilder.ReceiverRoutes(
                                 receiver,
                                 seed.Pickup,
                                 seed.DropOff))
                    {
                        work = SaturatingAdd(work, 1);
                        EvaluateRoute(
                            state,
                            receiver,
                            route,
                            [],
                            isNoOp: false,
                            ServiceQualityAllowance.Strict,
                            receiverFeasible,
                            receiverPruned,
                            relocation: receiverContext,
                            relocationRole: RelocationRole.Receiver);
                    }
                }

                if (receiverFeasible.Count == 0)
                {
                    continue;
                }

                var exploration = ExploreBestFirst(
                    state,
                    donor,
                    requests,
                    options,
                    ServiceQualityAllowance.Strict,
                    donorFeasible,
                    donorPruned,
                    new RelocationRoot(donorContext, seed.DonorSuffix));

                work = SaturatingAdd(work, exploration.WorkUnits);
                result.Add(donorFeasible.Values, donorPruned.Values);
                result.Add(receiverFeasible.Values, receiverPruned.Values);
            }

            result.Losses.Add(
                new RelocationCandidateLoss(
                    donor.Id,
                    work));
        }

        return result;
    }

    /// <summary>The root of a G2 donor search: D0's suffix and the declared move.</summary>
    private sealed record RelocationRoot(
        WaitingRiderRelocation Relocation,
        IReadOnlyList<RouteStop> Suffix);

    private sealed class RelocationGenerationResult
    {
        private readonly Dictionary<VehicleId, List<InsertionCandidate>> _candidates = [];
        private readonly Dictionary<VehicleId, List<CandidatePruneWitness>> _pruned = [];

        public List<RelocationCandidateLoss> Losses { get; } = [];

        public void Add(
            IEnumerable<InsertionCandidate> candidates,
            IEnumerable<CandidatePruneWitness> pruned)
        {
            foreach (var candidate in candidates)
            {
                (_candidates.TryGetValue(candidate.VehicleId, out var list)
                    ? list
                    : _candidates[candidate.VehicleId] = []).Add(candidate);
            }

            foreach (var witness in pruned)
            {
                (_pruned.TryGetValue(witness.VehicleId, out var list)
                    ? list
                    : _pruned[witness.VehicleId] = []).Add(witness);
            }
        }

        public VehicleCandidateSet MergeInto(VehicleCandidateSet set)
        {
            var hasCandidates = _candidates.TryGetValue(set.VehicleId, out var candidates);
            var hasPruned = _pruned.TryGetValue(set.VehicleId, out var pruned);

            if (!hasCandidates && !hasPruned)
            {
                return set;
            }

            return set with
            {
                Candidates = set.Candidates
                    .Concat(candidates ?? [])
                    .OrderBy(value => value.CandidateId, StringComparer.Ordinal)
                    .ToArray(),
                PrunedCandidates = set.PrunedCandidates
                    .Concat(pruned ?? [])
                    .OrderBy(value => value.CandidateId, StringComparer.Ordinal)
                    .ToArray(),
            };
        }
    }
}
