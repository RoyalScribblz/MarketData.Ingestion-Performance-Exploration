using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using BenchmarkDotNet.Order;

namespace MarketData.Ingestion.Parser.Benchmarks;

[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[MemoryDiagnoser]
[SimpleJob]
public class PriceUpdateParserBenchmarks
{
    private byte[] _sourceRandom = null!;
    private byte[] _sourceAlwaysTaken = null!;
    private byte[] _sourceNeverTaken = null!;
    private PriceUpdate[] _destination = null!;

    private long[] _priceTicks = null!;
    private long[] _flags = null!;

    private const int MessageCount = 1_000_000;

    [GlobalSetup]
    public void Setup()
    {
        _destination = new PriceUpdate[MessageCount];

        _sourceRandom = new byte[MessageCount * PriceUpdate.SizeBytes];
        _sourceAlwaysTaken = new byte[MessageCount * PriceUpdate.SizeBytes];
        _sourceNeverTaken = new byte[MessageCount * PriceUpdate.SizeBytes];

        var random = new Random(42);

        for (var i = 0; i < MessageCount; i++)
        {
            var offset = i * PriceUpdate.SizeBytes;

            var instrumentId = random.Next();
            var price = random.NextInt64();
            var quantity = random.Next();
            var timestamp = random.NextInt64();

            WriteInt(_sourceRandom, offset + 0, instrumentId);
            WriteLong(_sourceRandom, offset + 4, price);
            WriteInt(_sourceRandom, offset + 12, quantity);
            WriteInt(_sourceRandom, offset + 16, random.Next());
            WriteLong(_sourceRandom, offset + 20, timestamp);

            WriteInt(_sourceAlwaysTaken, offset + 0, instrumentId);
            WriteLong(_sourceAlwaysTaken, offset + 4, price);
            WriteInt(_sourceAlwaysTaken, offset + 12, quantity);
            WriteInt(_sourceAlwaysTaken, offset + 16, 1);
            WriteLong(_sourceAlwaysTaken, offset + 20, timestamp);

            WriteInt(_sourceNeverTaken, offset + 0, instrumentId);
            WriteLong(_sourceNeverTaken, offset + 4, price);
            WriteInt(_sourceNeverTaken, offset + 12, quantity);
            WriteInt(_sourceNeverTaken, offset + 16, 0);
            WriteLong(_sourceNeverTaken, offset + 20, timestamp);
        }

        _priceTicks = new long[MessageCount];
        _flags = new long[MessageCount];

        PriceUpdateParser.Parse(_sourceRandom, _destination);

        for (var i = 0; i < MessageCount; i++)
        {
            _priceTicks[i] = _destination[i].PriceTicks;
            _flags[i] = _destination[i].Flags & 1;
        }
    }

    /// <summary>
    /// Baseline cost of parsing raw bytes into an AoS representation.
    /// 
    /// This establishes the lower bound for ingestion throughput and shows
    /// how much time is spent purely on decoding and materialising messages,
    /// before any downstream processing occurs.
    /// </summary>
    [Benchmark]
    public int Parse()
    {
        return PriceUpdateParser.Parse(_sourceRandom, _destination);
    }

    /// <summary>
    /// Measures the cost of performing trivial scalar work immediately after parsing.
    /// 
    /// Used to show that simple arithmetic is cheap relative to parsing, and that
    /// adding straightforward computation does not significantly change throughput.
    /// </summary>
    [Benchmark]
    public long ParseAndSumPrices()
    {
        var count = PriceUpdateParser.Parse(_sourceRandom, _destination);

        long sum = 0;
        for (var i = 0; i < count; i++)
        {
            sum += _destination[i].PriceTicks;
        }

        return sum;
    }

    /// <summary>
    /// Demonstrates the impact of an unpredictable data-dependent branch
    /// in a hot loop following parsing.
    /// 
    /// Flags are intentionally random to defeat branch prediction and
    /// expose worst-case control-flow behaviour.
    /// </summary>

    [Benchmark]
    public long ParseAndSumPrices_WithBranch_Random()
    {
        var count = PriceUpdateParser.Parse(_sourceRandom, _destination);

        long sum = 0;
        for (var i = 0; i < count; i++)
        {
            if ((_destination[i].Flags & 1) != 0)
            {
                sum += _destination[i].PriceTicks;
            }
        }

        return sum;
    }

    /// <summary>
    /// Measures the cost of a predictable branch that is always taken.
    /// 
    /// This isolates branch overhead when the CPU's branch predictor can
    /// fully stabilise on a single outcome.
    /// </summary>

    [Benchmark]
    public long ParseAndSumPrices_WithBranch_AlwaysTaken()
    {
        var count = PriceUpdateParser.Parse(_sourceAlwaysTaken, _destination);

        long sum = 0;
        for (var i = 0; i < count; i++)
        {
            if ((_destination[i].Flags & 1) != 0)
            {
                sum += _destination[i].PriceTicks;
            }
        }

        return sum;
    }

    /// <summary>
    /// Measures the cost of a predictable branch that is never taken.
    /// 
    /// Serves as a comparison point against the always-taken case and
    /// highlights the cost difference between taken and fall-through paths.
    /// </summary>
    [Benchmark]
    public long ParseAndSumPrices_WithBranch_NeverTaken()
    {
        var count = PriceUpdateParser.Parse(_sourceNeverTaken, _destination);

        long sum = 0;
        for (var i = 0; i < count; i++)
        {
            if ((_destination[i].Flags & 1) != 0)
            {
                sum += _destination[i].PriceTicks;
            }
        }

        return sum;
    }

    /// <summary>
    /// Uses a branchless masking technique to conditionally aggregate values
    /// without introducing control-flow changes.
    /// 
    /// Intended to show when branchless code outperforms branching, and when
    /// it is slower due to additional arithmetic and data dependencies.
    /// </summary>
    [Benchmark]
    public long ParseAndSumPrices_Branchless()
    {
        var count = PriceUpdateParser.Parse(_sourceRandom, _destination);

        long sum = 0;
        for (var i = 0; i < count; i++)
        {
            var price = _destination[i].PriceTicks;
            var mask = -(long)(_destination[i].Flags & 1);
            sum += price & mask;
        }

        return sum;
    }

    /// <summary>
    /// Attempts SIMD aggregation directly on an Array-of-Structs layout.
    /// 
    /// This benchmark exists to demonstrate that SIMD alone does not compensate
    /// for poor data layout, as scalar extraction and packing dominate the cost.
    /// </summary>
    [Benchmark]
    public long ParseAndSumPrices_SIMDMasking_AoS()
    {
        var count = PriceUpdateParser.Parse(_sourceRandom, _destination);

        var width = Vector<long>.Count;
        var i = 0;

        var sumVec = Vector<long>.Zero;

        Span<long> prices = stackalloc long[Vector<long>.Count];
        Span<long> flags = stackalloc long[Vector<long>.Count];

        for (; i <= count - width; i += width)
        {
            for (var j = 0; j < width; j++)
            {
                prices[j] = _destination[i + j].PriceTicks;
                flags[j] = _destination[i + j].Flags & 1;
            }

            var priceVec = new Vector<long>(prices);
            var maskVec = Vector.Negate(new Vector<long>(flags));

            sumVec += Vector.BitwiseAnd(priceVec, maskVec);
        }

        long sum = 0;
        for (var j = 0; j < Vector<long>.Count; j++)
        {
            sum += sumVec[j];
        }

        for (; i < count; i++)
        {
            sum += _destination[i].PriceTicks & -(long)(_destination[i].Flags & 1);
        }

        return sum;
    }

    /// <summary>
    /// Performs SIMD aggregation on a Structure-of-Arrays layout using Vector&lt;T&gt;.
    /// 
    /// This isolates the benefit of contiguous, homogeneous data for SIMD and
    /// demonstrates how layout changes unlock substantial throughput gains.
    /// </summary>
    [Benchmark]
    public long SumPrices_SIMDMasking_SoA()
    {
        var count = _priceTicks.Length;
        var width = Vector<long>.Count;

        var i = 0;
        var sumVec = Vector<long>.Zero;

        for (; i <= count - width; i += width)
        {
            var prices = new Vector<long>(_priceTicks, i);
            var flags = new Vector<long>(_flags, i);

            var mask = Vector.Negate(flags);
            sumVec += Vector.BitwiseAnd(prices, mask);
        }

        long sum = 0;
        for (var j = 0; j < Vector<long>.Count; j++)
        {
            sum += sumVec[j];
        }

        for (; i < count; i++)
        {
            sum += _priceTicks[i] & -_flags[i];
        }

        return sum;
    }
    
    /// <summary>
    /// Performs the same SIMD aggregation as <see cref="SumPrices_SIMDMasking_SoA"/>,
    /// but using explicit AVX2 intrinsics.
    /// 
    /// This benchmark quantifies the incremental benefit of intrinsics over
    /// portable SIMD once layout and algorithm are already optimal.
    /// </summary>
    [Benchmark]
    public long SumPrices_AVX2Masking_SoA()
    {
        if (!Avx2.IsSupported)
        {
            return 0;
        }

        var prices = _priceTicks;
        var flags = _flags;
        var count = prices.Length;

        var i = 0;
        var sumVec = Vector256<long>.Zero;

        for (; i <= count - 4; i += 4)
        {
            var priceVec = Vector256.LoadUnsafe(ref prices[i]);
            var flagVec  = Vector256.LoadUnsafe(ref flags[i]);

            var mask = Avx2.CompareEqual(flagVec, Vector256<long>.One);
            sumVec = Avx2.Add(sumVec, Avx2.And(priceVec, mask));
        }

        var sum = sumVec.GetElement(0)
                  + sumVec.GetElement(1)
                  + sumVec.GetElement(2)
                  + sumVec.GetElement(3);

        for (; i < count; i++)
        {
            sum += prices[i] & -flags[i];
        }

        return sum;
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset + 0] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteLong(byte[] buffer, int offset, long value)
    {
        buffer[offset + 0] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
        buffer[offset + 4] = (byte)(value >> 32);
        buffer[offset + 5] = (byte)(value >> 40);
        buffer[offset + 6] = (byte)(value >> 48);
        buffer[offset + 7] = (byte)(value >> 56);
    }
}
