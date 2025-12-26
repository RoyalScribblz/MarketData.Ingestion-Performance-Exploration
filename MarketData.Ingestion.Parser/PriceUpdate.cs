using System.Runtime.InteropServices;

namespace MarketData.Ingestion.Parser;

/// <summary>
/// Fixed-size binary representation of a market data price update.
/// 
/// This struct uses an explicit 32-byte layout to allow zero-copy parsing
/// from a byte stream using unsafe reads. The layout is little-endian and
/// stable by design, making it suitable for high-throughput ingestion where
/// allocation, reflection, and per-field parsing overhead must be avoided.
/// 
/// Padding is included to keep the size constant and alignment predictable,
/// even though the padding itself is not semantically meaningful.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = SizeBytes)]
public struct PriceUpdate
{
    public const int SizeBytes = 32;
    
    [FieldOffset(0)]
    public int InstrumentId;
    
    [FieldOffset(4)]
    public long PriceTicks;
    
    [FieldOffset(12)]
    public int Quantity;
    
    [FieldOffset(16)]
    public int Flags;
    
    [FieldOffset(20)]
    public long Timestamp;
    
    [FieldOffset(28)]
    public int Padding;
}