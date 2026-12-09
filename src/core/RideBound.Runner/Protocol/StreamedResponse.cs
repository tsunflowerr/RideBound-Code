namespace RideBound.Runner.Protocol;

public sealed class StreamedResponse
{
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> _parts;

    public StreamedResponse(IReadOnlyList<ReadOnlyMemory<byte>> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = parts;
    }

    public async ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken)
    {
        foreach (var part in _parts)
        {
            await stream.WriteAsync(part, cancellationToken).ConfigureAwait(false);
        }
    }
}
