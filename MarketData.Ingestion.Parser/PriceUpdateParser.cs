using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MarketData.Ingestion.Parser;

public static class PriceUpdateParser
{
    /// <summary>
    /// Parses a contiguous byte buffer into a span of <see cref="PriceUpdate"/> structs
    /// using fixed offsets and unaligned reads.
    /// 
    /// This method is designed for high-throughput ingestion: it performs no allocations,
    /// assumes a stable little-endian binary layout, and avoids per-field abstractions
    /// in favour of explicit offset-based reads. The caller controls all memory ownership
    /// and capacity.
    /// 
    /// The return value indicates how many complete messages were parsed; any trailing
    /// bytes or excess destination capacity are ignored.
    /// </summary>
    public static int Parse(ReadOnlySpan<byte> source, Span<PriceUpdate> destination)
    {
        var updateCount = source.Length / PriceUpdate.SizeBytes;
        if (updateCount > destination.Length)
        {
            updateCount = destination.Length;
        }

        ref var sourceReference = ref MemoryMarshal.GetReference(source);
        ref var destinationReference = ref MemoryMarshal.GetReference(destination);

        for (var i = 0; i < updateCount; i++)
        {
            var offset = i * PriceUpdate.SizeBytes;
            ref var messageStart = ref Unsafe.Add(ref sourceReference, offset);
            ref var destinationStruct = ref Unsafe.Add(ref destinationReference, i);

            destinationStruct.InstrumentId = Unsafe.ReadUnaligned<int>(ref messageStart);
            destinationStruct.PriceTicks = Unsafe.ReadUnaligned<long>(ref Unsafe.Add(ref messageStart, 4));
            destinationStruct.Quantity = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref messageStart, 12));
            destinationStruct.Flags = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref messageStart, 16));
            destinationStruct.Timestamp = Unsafe.ReadUnaligned<long>(ref Unsafe.Add(ref messageStart, 20));
        }

        return updateCount;
    }
}