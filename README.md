# MarketData.Ingestion

This repository is a focused exploration of **high-performance market data ingestion in C#**, starting from a simple binary parser and progressing through increasingly aggressive optimisation techniques.

The goal is not to build a production feed handler, but to **understand where performance actually comes from** by measuring one variable at a time.

---

## Motivation

Most .NET developers spend their time in allocation-heavy, abstraction-rich code paths. This project deliberately goes in the opposite direction:

- Fixed binary layouts
- Zero-allocation parsing
- Explicit memory ownership
- Branch prediction effects
- Data layout trade-offs (AoS vs SoA)
- SIMD and CPU intrinsics

All results are backed by **BenchmarkDotNet measurements**, not assumptions.

---

### MarketData.Ingestion.Parser
Low-level parsing and transport types.

- `PriceUpdate`
  - Fixed 32-byte binary layout
  - Explicit offsets
  - Designed for zero-copy parsing


- `PriceUpdateParser`
  - Parses `ReadOnlySpan<byte>` into `Span<PriceUpdate>`
  - No allocations
  - No abstractions
  - Unsafe, offset-based reads by design

This layer represents **ingestion**, not domain modelling.

---

### MarketData.Ingestion.Parser.Benchmarks
A suite of benchmarks that progressively answer specific performance questions.

Each benchmark exists for a reason and documents its own conclusion.

---

## What is being measured

The benchmarks are intentionally structured to tell a story:

### 1. Parsing cost
Establishes the baseline cost of decoding raw bytes into structured data.

**Conclusion:** parsing is memory-bound and dominates naive pipelines.

---

### 2. Scalar aggregation
Adds trivial arithmetic after parsing.

**Conclusion:** arithmetic is cheap; data movement is not.

---

### 3. Branch predictability
Compares:
- Always-taken branches
- Never-taken branches
- Random, unpredictable branches

**Conclusion:** unpredictable branches are catastrophic for throughput.

---

### 4. Branchless techniques
Replaces branches with masking.

**Conclusion:** branchless code helps only when branches are unpredictable.

---

### 5. SIMD on Array-of-Structs (AoS)
Attempts vectorisation without changing data layout.

**Conclusion:** SIMD cannot compensate for poor layout.

---

### 6. SIMD on Structure-of-Arrays (SoA)
Separates fields into homogeneous arrays and re-runs SIMD aggregation.

**Conclusion:** data layout matters more than instruction choice.

---

### 7. AVX2 intrinsics
Reimplements the SIMD loop using explicit AVX2 intrinsics.

**Conclusion:** intrinsics provide last-mile gains (~10–15%) once everything else is correct.

---

## Key lessons captured by this repo

- Parsing dominates until proven otherwise
- Branch predictability matters more than arithmetic
- Branchless code is a defensive optimisation
- SIMD amplifies good layout and punishes bad layout
- AoS is convenient; SoA is fast
- `Vector<T>` gets most of the SIMD benefit
- Intrinsics are only worth it at the end

In short:

> **Data layout decisions dwarf instruction-level optimisation.**

---

## Hardware assumptions

Benchmarks were run on a modern x64 CPU with AVX2 support.

- SIMD results assume `Vector<long>.Count >= 4`
- AVX2 benchmarks are guarded with `Avx2.IsSupported`

Results will vary across CPUs, but the *relative conclusions* should hold.

---

## What this is not

- Not a complete market data system
- Not a networking or feed-handling implementation
- Not a recommendation to write all code this way

This is an **educational, measurement-driven exploration**.

---

## How to run

Run the benchmarks in Release mode:

```bash
dotnet run -c Release --project MarketData.Ingestion.Parser.Benchmarks
````

BenchmarkDotNet output includes:

* Mean
* Error
* Standard deviation
* Allocation counts

---
