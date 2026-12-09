using RideBound.Application.State;
using RideBound.Contracts.Protocol;
using RideBound.Contracts.Serialization;
using RideBound.Runner.StateAudit;

namespace RideBound.Runner.Protocol;

// The canonical bytes of a state and the inputs of the state and decision hashes.
public sealed partial class RunnerSession
{
    private IReadOnlyList<ReadOnlyMemory<byte>> CreateCanonicalInputParts(
        byte[] canonicalBatch)
    {
        var parts = new List<ReadOnlyMemory<byte>>
        {
            "{\"eventBatch\":"u8.ToArray(),
            canonicalBatch,
        };

        var identity = new CanonicalBuffer(160);
        identity.Raw(",\"stateIdentityBefore\":"u8);
        var item = new CanonicalObject(identity);
        item.Member("epochId"u8).Integer(_appliedEpoch);
        item.Member("nextEventSeq"u8).Integer(_nextEventSequence);
        item.Member("simTimeMs"u8).Integer(_simulationTimeMilliseconds);
        item.Member("stateHash"u8).String(_stateHash.Value);
        item.End();
        identity.Byte((byte)'}');
        parts.Add(identity.ToArray());
        return parts;
    }

    private CanonicalSegments CanonicalOf(OnlineState state)
    {
        if (_committedCanonical is { } committed && ReferenceEquals(committed.State, state))
        {
            return committed.Canonical;
        }

        return OnlineStateCanonicalWriter.Write(state, _canonicalCache);
    }

    /// <summary>The canonical v1 bytes of one immutable state object.</summary>
    private sealed record CanonicalStateBytes(
        OnlineState State,
        CanonicalSegments Canonical);
}
