# Mercury — Arbitrary-Precision Arithmetic Library

Mercury is a C library for arbitrary-precision floating-point arithmetic. It stores numbers in a base-2³² positional format and exposes every operation through a caller-supplied scratch-stack, making all computation deterministic in memory use and compatible with GPU (CUDA) execution alongside CPU.

The `.NET` binding (`Mercury.net`) wraps the C API in the `UltraNumber` class with operator overloading and thread-local stack management.

From a configured NewAge workspace, use `newage_csproj apply MyApp.csproj Mercury`
to reference UltraNumber.dll in a .NET 10 project. Build the native Mercury
library too and keep its lane available at runtime. The manifest configures
the managed reference only. Try `newage_csproj check Mercury` to verify
the active lane. Inspection associates UltraNumber.dll with Mercury. See the [consumer guide](CSProj-Manifests.md).

---

## Number Representation

A Mercury number is an array of `Precision + 2` unsigned 32-bit words (`uint[]`):

| Index | Contents |
|-------|----------|
| `[0]` | Flags — bit 0 is the sign (`1` = negative, `0` = positive) |
| `[1]` | Base-2³² word exponent (stored as `uint`, interpreted signed 32-bit `int`) |
| `[2 … Precision+1]` | Mantissa words, least-significant word first in ascending place order (`[2]` is lowest place, `[Precision+1]` is highest place at the exponent) |

`Precision` is the number of 32-bit mantissa words. Common choices:

| Precision | Bits | Approx decimal digits |
|-----------|------|-----------------------|
| 8 | 256 | ~77 |
| 16 | 512 | ~154 |
| 32 | 1024 | ~308 |
| 128 | 4096 | ~1233 |

All functions take `Precision` as an explicit parameter — the same buffer can be reinterpreted at a different precision by `mercuryLoadExtendMercury`.

### Numerical Domain & Exponent Range Invariant

A Mercury number with precision $P$ and word exponent $e$ represents:

$$V = (-1)^{\text{sign}} \sum_{p=0}^{P-1} \text{val}[2+p] \cdot (2^{32})^{e - P + 1 + p}$$

- **Mantissa Window**: The limbs occupy word places spanning $[e - P + 1, e]$, where `val[Precision+1]` is at place $e$ and `val[2]` is at place $e - P + 1$.
- **Limb Position Addressing**: Limb positions (`Place`) are represented throughout the API as signed 32-bit integers (`int Place`, e.g., in `mercuryGetAt` and `mercurySetAt`).
- **Domain Invariant**: For precision $P$, the lowest limb place $e - P + 1$ must satisfy $e - P + 1 \ge \text{INT32\_MIN} = -2^{31}$. Consequently:
  - **Lowest supported word exponent**: $e_{\min}(P) = \text{INT32\_MIN} + P - 1$
  - **Highest supported word exponent**: $e_{\max} = \text{INT32\_MAX} = 2^{31} - 1$
- **Hexadecimal Exponents**: Since each 32-bit word corresponds to 8 hexadecimal digits (nibbles), the highest hexadecimal digit place of limb $e$ is $H = e \times 8 + 7$.
  - At $e_{\min}(P)$, the lowest valid hexadecimal exponent for a normalized number is $H_{\min}(P) = (\text{INT32\_MIN} + P) \times 8 - 1$.
  - At $e_{\max}$, the highest valid hexadecimal exponent is $H_{\max} = \text{INT32\_MAX} \times 8 + 7 = 0\text{x}3\text{FFFFFFFF} = 17,179,869,183$.
- **Underflow & Boundary Handling**: Exponent values below $e_{\min}(P)$ underflow Mercury's representable numerical domain. When parsing strings (`mercuryFromString`), out-of-range or underflowing exponents predictably load as zero (`0`) without integer wrapping or undefined behavior.

---

## String Format

Mercury reads and writes numbers in **hexadecimal scientific notation**:

```
[-]HEXDIGITS[.HEXDIGITS][@[+-]HEXEXPONENT]
```

- The integer and fractional parts are hex digits (0–9, A–F).
- `@` separates the coefficient from the base-16 exponent (analogous to `e` in decimal notation).
- `+` / `-` prefixes are accepted; uppercase and lowercase hex are both valid on input.

Examples:
- `3.243F6A88...` — π in hex
- `2.B7E15162...` — e in hex
- `-1.8@3` — −1.5 × 16³

`mercuryHexStringGetPrecision` infers a suitable `Precision` value from a string, so you can parse an arbitrarily long hex literal without guessing the size upfront.

---

## The Scratch Stack

Every arithmetic function needs temporary workspace. Mercury manages this through a caller-owned byte buffer called the **stack**.

The stack is a contiguous block of memory. The first `sizeof(ulong)` bytes store the current allocation offset. `mercuryStackAlloc` bumps the offset forward; `mercuryStackFree` bumps it back. This makes scratch allocation O(1) and completely deterministic — no heap fragmentation, no GC pressure.

### Stack Lifecycle

```c
// Allocate a 2 MB scratch stack
void *stack = mercuryAllocateStack(2 * 1024 * 1024);

// ... do work ...

mercuryDeallocateStack(stack);
```

### Scratch Allocation Pattern

Inside a function that needs temporaries:

```c
slong mark = mercuryStackOffset(stack);            // optional: save mark

uint *tmp = mercuryStackAlloc(stack, (Precision + 2) * sizeof(uint));
// ... use tmp ...
mercuryStackFree(stack, (Precision + 2) * sizeof(uint));  // must match alloc size
```

Frees must be issued in reverse-allocation order (LIFO). There is no bounds checking — size the stack generously.

### Thread Safety

Each thread needs its own stack. In .NET, `UltraNumber.Imports.Stack` is `[ThreadStatic]`, so every thread allocates independently. The CUDA entry point `mercuryThreadedStackGet(thread, master)` returns a thread-indexed sub-stack from a shared master buffer.

---

## C API Reference

All symbols are declared in `Mercury.h` and `MercuryCPU.h`. On Windows they use `__declspec(dllexport/dllimport)`; on Linux the API has default visibility. The public C ABI uses the `mercspec` macro, which expands to `extern "C" MERCURY_API` for clean C linkage from C++ callers. CUDA-compatible helper macros are kept separate from the host DLL/shared-library export surface, so the same codebase can support CPU builds while preserving a path toward `__host__ __device__` execution where appropriate.

The `mercspec` macro expands to `extern "C" MERCURY_API`, giving clean C linkage from C++ callers.

### Stack Management (`MercuryCPU.h`)

```c
void *mercuryAllocateStack(long Size);
void  mercuryDeallocateStack(void *stack);

// Debug — prints the number to stdout in hex notation
void  mercuryPrint(void *stack, int Precision, uint *val);
```

### Stack Operations (`Mercury.h`)

```c
void *mercuryStackAlloc(void *stack, int size);   // bump-allocate `size` bytes
void  mercuryStackFree (void *stack, int size);   // LIFO free
slong mercuryStackOffset(void *stack);            // current byte offset

// GPU: get a per-thread sub-stack from a master buffer
void *mercuryThreadedStackGet(int thread, void *master);
```

### Load / Convert

```c
void mercuryLoadZero  (void *stack, int Precision, uint *val);
void mercuryLoadRaw   (void *stack, int Precision, uint *val,
                       bool Negative, int exp, uint *digits, int digitsLen);
void mercuryLoadMercury(void *stack, int Precision, uint *a, uint *val);       // copy a → val
void mercuryLoadExtendMercury(void *stack, int OldPrecision, int Precision,
                               uint *a, uint *val);                            // re-precision

void mercuryLoadInt   (void *stack, int Precision, uint *val, int    a);
void mercuryLoadUint  (void *stack, int Precision, uint *val, uint   a);
void mercuryLoadLong  (void *stack, int Precision, uint *val, slong  a);
void mercuryLoadUlong (void *stack, int Precision, uint *val, ulong  a);
void mercuryLoadDouble(void *stack, int Precision, uint *val, double a);
```

### Inspect

```c
int    mercuryNibbles(void *stack, int Precision, uint *val);          // hex digit count
double mercuryToDouble(void *stack, int Precision, uint *a);
bool   mercuryIsZero  (int Precision, uint *val);
uint   mercuryGetAt   (int Precision, uint *a, int Place);             // word at index
int    mercuryGetBit  (void *stack, int Precision, int Place, uint *a);
```

### String I/O

```c
int  mercuryHexStringGetPrecision(void *stack, const char *Input); // infer Precision
void mercuryFromString(void *stack, int Precision, const char *Input, uint *val);
int  mercuryToString  (void *stack, int Precision, uint *val, char *buffer, int len);
```

`mercuryToString` returns the number of bytes written (excluding the null terminator). Pass a buffer of at least `Precision * 9 + 32` bytes to be safe.

### Comparison

```c
int mercuryAbsCmp(int Precision, uint *a, uint *b); // ignore sign; returns −1, 0, +1
int mercuryCmp   (int Precision, uint *a, uint *b); // signed;  returns −1, 0, +1
```

Neither comparison function needs a stack.

### Shift and Power-of-Two

```c
void mercuryShift(void *stack, int Precision, uint *a, int shift, uint *val);
// shift > 0: left bit-shift (multiply by 2^shift); shift < 0: right bit-shift (divide by 2^(-shift))

void mercury_2Pow(void *stack, int Precision, int Place, uint *val);
// val = 2^Place  (Place may be negative)
```

### Arithmetic

Signed variants respect the sign bit; absolute variants operate on magnitudes only.

```c
void mercuryAdd   (void *stack, int Precision, uint *a, uint *b, uint *val);
void mercurySub   (void *stack, int Precision, uint *a, uint *b, uint *val);
void mercuryMul   (void *stack, int Precision, uint *a, uint *b, uint *val);
void mercuryDiv   (void *stack, int Precision, uint *a, uint *b, uint *val);

void mercuryAbsAdd(void *stack, int Precision, uint *a, uint *b, uint *val);
void mercuryAbsSub(void *stack, int Precision, uint *a, uint *b, uint *val);
void mercuryAbsMul(void *stack, int Precision, uint *a, uint *b, uint *val);
void mercuryAbsDiv(void *stack, int Precision, uint *a, uint *b, uint *val);
```

All output pointers (`val`) may alias an input (`a` or `b`) — the implementation handles aliasing internally by staging through scratch.

### Advanced Math

```c
void mercurySqr    (void *stack, int Precision, uint *a,           uint *val); // a²
void mercurySqrt   (void *stack, int Precision, uint *a,           uint *val); // √a
void mercuryPow    (void *stack, int Precision, uint *a, uint *b,  uint *val); // a^b
void mercuryRoot   (void *stack, int Precision, uint *a, uint *b,  uint *val); // a^(1/b)
void mercuryLog    (void *stack, int Precision, uint *a, uint *b,  uint *val); // log_b(a) fast
void mercuryLogSlow(void *stack, int Precision, uint *a, uint *b,  uint *val); // log_b(a) constructive
```

### Support Operations and Rounding (`Mercury.h`)

```c
void   mercuryRoundPlaces(void *stack, int Precision, uint *a, int places, uint *val);
void   mercuryLoadRawRound(void *stack, int Precision, uint *val, bool Negative, int exp, uint *digits, int digitsLen);
bool   mercuryHasFraction(void *stack, int Precision, uint *a);
bool   mercuryIsInteger  (void *stack, int Precision, uint *a);
void   mercuryAbs        (void *stack, int Precision, uint *a, uint *val);
void   mercuryNeg        (void *stack, int Precision, uint *a, uint *val);
void   mercuryRound      (void *stack, int Precision, uint *a, uint *val);
void   mercuryTrunc      (void *stack, int Precision, uint *a, uint *val);
void   mercuryFloor      (void *stack, int Precision, uint *a, uint *val);
void   mercuryCeil       (void *stack, int Precision, uint *a, uint *val);
void   mercuryFrac       (void *stack, int Precision, uint *a, uint *val);
void   mercuryCopySign   (void *stack, int Precision, uint *mag, uint *sign, uint *val);
void   mercuryMin        (void *stack, int Precision, uint *a, uint *b, uint *val);
void   mercuryMax        (void *stack, int Precision, uint *a, uint *b, uint *val);
bool   mercurySetAt      (int Precision, uint *a, int Place, uint value);
bool   mercurySetAtWithNormalize(void *stack, int Precision, uint *a, int Place, uint value);
```

In Sigma-style operational notation, this is the Power Tier:

```text
C = A pow B;   // combine base and exponent
A = C root B;  // recover the base
B = C log A;   // recover the exponent
```

Mercury follows that same structure at the implementation level: `pow`, `root`, and `log` are not isolated functions, but related operations in the same algebraic tier.

`mercuryLog` and `mercuryLogSlow` both compute log base `b` of `a`. Conceptually, the logarithm is solved as the inverse of exponentiation: find the exponent `x` such that `b^x = a`.

Both implementations use a constructive exponent-search strategy over binary places. They test candidate exponent values by raising `b` to the candidate power and comparing the result against `a`. Fractional exponent refinement is driven through repeated square roots, because each square root corresponds to halving the current exponent step.

`mercuryLog` is the optimized implementation: it carries forward the current accumulated power and refines it as the candidate exponent changes. `mercuryLogSlow` is the simpler reference implementation: it recomputes candidate powers more directly and is useful for comparison or verification.
---

## C Usage Example

```c
#include "MercuryCPU.h"

int main(void)
{
    const int Precision = 32;   // 1024 bits
    void *stack = mercuryAllocateStack(4 * 1024 * 1024);

    uint a[Precision + 2];
    uint b[Precision + 2];
    uint r[Precision + 2];
    char buf[4096];

    mercuryLoadDouble(stack, Precision, a, 2.0);
    mercuryLoadDouble(stack, Precision, b, 0.5);

    mercuryPow(stack, Precision, a, b, r);   // r = 2^0.5 = √2

    mercuryToString(stack, Precision, r, buf, sizeof(buf));
    printf("sqrt(2) = %s\n", buf);           // hex: 1.6A09E667F3BCD...

    mercuryDeallocateStack(stack);
    return 0;
}
```

### Computing e via Taylor series (C)

```c
void ComputeE(void *stack, int Precision, uint *val)
{
    int P = Precision + 1;   // one extra word for guard digits

    uint *acc   = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));
    uint *n     = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));
    uint *fact  = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));
    uint *term  = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));
    uint *prev  = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));
    uint *one   = mercuryStackAlloc(stack, (P + 2) * sizeof(uint));

    mercuryLoadUint(stack, P, acc,  2);
    mercuryLoadUint(stack, P, n,    1);
    mercuryLoadUint(stack, P, fact, 1);
    mercuryLoadUint(stack, P, one,  1);

    do {
        mercuryAdd(stack, P, n, one, n);          // n++
        mercuryMul(stack, P, fact, n, fact);       // fact *= n
        mercuryDiv(stack, P, one, fact, term);     // term = 1/fact
        mercuryLoadMercury(stack, P, acc, prev);
        mercuryAdd(stack, P, acc, term, acc);      // acc += term
    } while (mercuryCmp(P, prev, acc) != 0);

    mercuryLoadRaw(stack, Precision, val,
                   acc[0] & 1, acc[1], acc + 2, P);

    for (int i = 0; i < 6; i++)
        mercuryStackFree(stack, (P + 2) * sizeof(uint));
}
```

---

## .NET API — `UltraNumber`

Namespace: `Mercury.net`  
Assembly: references `UltraNumber` project, which P/Invokes into `Mercury.dll` / `libMercury.so`.

### Setup (per thread)

```csharp
// Set precision to 128 words (4096 bits) and allocate a 1 MB scratch stack:
UltraNumber.SetPrecisionAndAllocateStack(128, 1024 * 1024);
```

`Precision` and `Stack` are `[ThreadStatic]` — call setup on every thread that will use `UltraNumber`.

The default precision if `SetPrecision` is never called is **8** (256 bits).

### Constructors and Conversions

```csharp
UltraNumber x = new UltraNumber();          // zero at current precision
UltraNumber x = new UltraNumber(3.14);     // from double
UltraNumber x = new UltraNumber(other);    // copy

// Implicit conversions
UltraNumber x = 42.0;                      // double → UltraNumber
UltraNumber x = "3.243F6A88...";          // hex string → UltraNumber (via Parse)

// Explicit conversion
double d = (double)x;
```

### Operators

| Operator | Operation |
|----------|-----------|
| `a + b` | Addition |
| `a - b` | Subtraction |
| `a * b` | Multiplication |
| `a / b` | Division |
| `a << n` | Left bit-shift by `n` bits (multiplies by 2ⁿ) |
| `a >> n` | Right bit-shift by `n` bits (divides by 2ⁿ) |
| `==`, `!=`, `<`, `<=`, `>`, `>=` | Signed comparison |

### Static Methods

```csharp
UltraNumber UltraNumber.Abs(UltraNumber a)
UltraNumber UltraNumber.Neg(UltraNumber a)
UltraNumber UltraNumber.TwoPow(int place)          // 2^place
UltraNumber UltraNumber.Sqrt(UltraNumber a)        // √a
UltraNumber UltraNumber.Sqr(UltraNumber a)         // a²
UltraNumber UltraNumber.Pow(UltraNumber a, UltraNumber b)     // a^b
UltraNumber UltraNumber.Root(UltraNumber a, UltraNumber b)    // a^(1/b)
UltraNumber UltraNumber.Log(UltraNumber a, UltraNumber b)     // log_b(a)
UltraNumber UltraNumber.LogSlow(UltraNumber a, UltraNumber b) // log_b(a) reference search
int         UltraNumber.Compare(UltraNumber a, UltraNumber b)    // signed: -1, 0, 1
int         UltraNumber.AbsCompare(UltraNumber a, UltraNumber b) // magnitude: -1, 0, 1
UltraNumber UltraNumber.Parse(string s)
UltraNumber UltraNumber.Interpolate(UltraNumber a, UltraNumber b, UltraNumber x) // a + (b - a) * x
UltraNumber UltraNumber.Round(UltraNumber a)
UltraNumber UltraNumber.Trunc(UltraNumber a)
UltraNumber UltraNumber.Floor(UltraNumber a)
UltraNumber UltraNumber.Ceil(UltraNumber a)
UltraNumber UltraNumber.Frac(UltraNumber a)
UltraNumber UltraNumber.CopySign(UltraNumber mag, UltraNumber sign)
UltraNumber UltraNumber.Min(UltraNumber a, UltraNumber b)
UltraNumber UltraNumber.Max(UltraNumber a, UltraNumber b)
bool        UltraNumber.IsZero(UltraNumber a)
bool        UltraNumber.HasFraction(UltraNumber a)
bool        UltraNumber.IsInteger(UltraNumber a)
int         UltraNumber.GetBit(UltraNumber a, int place)
uint        UltraNumber.GetAt(UltraNumber a, int place)
bool        UltraNumber.SetAt(UltraNumber a, int place, uint value)
bool        UltraNumber.SetAtWithNormalize(UltraNumber a, int place, uint value)
```

### Instance Methods

```csharp
string  x.ToString()   // hex string representation
bool    x.Equals(object obj)
int     x.GetHashCode()
```

### Precision Management

```csharp
UltraNumber.SetPrecision(int precision);
IntPtr UltraNumber.AllocateThreadStack(long size);    // returns the stack pointer
UltraNumber.SetPrecisionAndAllocateStack(int precision, long size);  // combined
```

Changing `Precision` mid-session is supported. Reading `Elements` after a precision change automatically re-packs the internal buffer.

### Serialization

`UltraNumber` implements `ISerializable`. It serializes as a `(Precision, Hex)` pair using `BinaryFormatter` or any `IFormatter`. Deserializing at a different active precision is handled correctly.

### .NET Usage Example

```csharp
using Mercury.net;

UltraNumber.SetPrecisionAndAllocateStack(64, 1024 * 1024);  // 2048-bit

UltraNumber e = 0;
UltraNumber factorial = 1;

for (int n = 0; n < 200; n++)
{
    if (n > 0) factorial *= (double)n;
    e += 1.0 / factorial;
}

Console.WriteLine(e);   // prints hex approximation of e
```

---

## Building

Mercury is built as a shared library (`SHARED` in CMake):

```cmake
add_library(Mercury SHARED Mercury.c MercuryCPU.c MercuryStrings.c)
target_compile_definitions(Mercury PRIVATE BUILD_MERCURY)
newage_configure_native_paths(Mercury)
shuttle(Mercury lib)
```

The `BUILD_MERCURY` definition triggers `dllexport` on Windows. Consumers must link against `Mercury` and include the `Mercury.h` / `MercuryCPU.h` headers.

The `.NET` project (`UltraNumber/UltraNumber.csproj`) targets **.NET 10.0** and locates the native library through the standard `DllImport("Mercury")` search path. The post-build step calls `NewAge_stage.sh` to copy the assembly into the workspace `DotNet/Libs` lane.

---

## Implementation Notes

- **No heap allocation during arithmetic** — all temporaries come from the caller-supplied stack. This makes Mercury suitable for real-time contexts and GPU kernels where `malloc` is unavailable.
- **Aliasing is safe** — output `val` may point to the same buffer as any input; the library stages intermediate results through scratch before writing the final answer.
- **Guard digits** — the test and demo code consistently computes at `Precision + 1` internally, then truncates to `Precision` on output via `mercuryLoadRaw`. This prevents the last word from accumulating rounding error.
- **Convergence loops** — iterative algorithms (e, π, log, sqrt) detect convergence by comparing the result before and after each term; the loop exits when two consecutive values are bit-identical at the working precision.
