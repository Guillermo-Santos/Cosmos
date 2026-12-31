# Cosmos experiment — direct native storage from C#

This experimental branch lets a Cosmos kernel read a C global or take the address of a linker symbol directly from C#. The build gives each annotated static field its own linker symbol and lets LLD resolve it to the requested address.

The proof of concept replaces data access trampolines in the boot path, exception frame lookup, interface dispatch, interrupt tables, ACPI and context switching. Native routines still execute CPU instructions and handle interrupt entry.

## What changed in the benchmarks

The clearest improvement came from [processing one million packets](tests/Kernels/Cosmos.Kernel.Tests.NativePackets/Kernel.cs). The baseline calls a native getter and setter for each packet. The experimental kernel reads and updates the same queue cursor through a bound field. Both run the same IPv4 checksum and UDP filtering code over a simulated receive ring.

| Architecture | gen3 median | Direct median | Paired time reduction (95% CI) | Fewer guest instructions |
| --- | ---: | ---: | ---: | ---: |
| x64 | 130.25 ms | 79.56 ms | **38.77%** (37.35–40.59%) | 7.32% |
| ARM64 | 109.01 ms | 72.62 ms | **34.23%** (31.89–35.25%) | 11.40% |

These measurements compare .NET 11 Debug builds against `gen3` at `63655f1d90` under QEMU 10.2.2. Each architecture used 12 alternating boot pairs for timing and three separate pairs for instruction counting. The percentages are medians of paired changes. Three pairs are too few for an instruction count confidence interval.

Boot time and interface dispatch showed no clear change on either architecture. The packet results describe this simulated workload. QEMU can amplify call overhead, and these measurements do not establish a speedup on physical hardware. [Run the comparison](#compare-two-kernel-builds) to measure your own checkout.

## What the C# code looks like

[BootNative.cs](src/Cosmos.Kernel.Core/Bridge/Import/BootNative.cs) shows two different uses of the same attribute.

```csharp
using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

internal static unsafe class BootNative
{
    [NativeSymbol("g_bootStackTop")]
    internal static nuint StackTop { get; }

    [NativeSymbol("__Modules_start")]
    private static nint s_modulesStart;

    internal static nint* ModulesStart => (nint*)Unsafe.AsPointer(ref s_modulesStart);
}
```

- **Read a value.** `BootNative.StackTop` loads the value that [kmain.c](src/Cosmos.Kernel/Bootstrap/kmain.c) stored in `g_bootStackTop`. The getter gives C# callers read-only access. Native code can still update the storage.
- **Take an address.** `BootNative.ModulesStart` returns the address of the linker boundary. Reading `s_modulesStart` directly would load the first machine word there. A boundary can mark an empty section, so even that first load may be invalid.

[NativeAddress](src/Cosmos.Build.API/Attributes/NativeAddressAttribute.cs) binds to a fixed **virtual address** instead of a named symbol. This example reads four bytes eight bytes into the test kernel image.

```csharp
internal static class KernelImage
{
    [NativeAddress(0xFFFF_FFFF_8000_0008)]
    internal static uint OffsetWord { get; }
}
```

Prefer [NativeSymbol](src/Cosmos.Build.API/Attributes/NativeSymbolAttribute.cs) when the linker knows the location. A fixed address depends on the memory layout and creates no mapping. A pointer-typed field reads a pointer **stored at** the target address.

## How the build works

1. During [WriteIlcRsp](src/Cosmos.Build.Ilc/build/Cosmos.Build.Ilc.targets), the [PrepareNativeFields](src/Cosmos.Build.Ilc/Tasks/PrepareNativeFields.cs) MSBuild task scans kernel assemblies and references before NativeAOT compilation. It writes private copies of affected assemblies under `cosmos/native/bindings/`.
2. The task finds the field or auto-property backing field and assigns a zero-filled `FieldRVA` placeholder of the correct size. ILC can now emit an independent relocation for each field, even for multiple fields in one type. No generated holder types are needed.
3. For a getter-only auto-property, the task clears `initonly` on the backing field in the private copy. This keeps ILC from treating the placeholder as a constant. The property still has no setter.
4. The task predicts each ILC symbol name and writes LLD arguments to `cosmos/native/<assembly>.bindings.rsp`. The [link step](src/Cosmos.Build.Common/build/Cosmos.Build.Common.targets) includes this file in its cache inputs. LLD resolves references to the native symbol or absolute address.

For example, the .NET 11 build emits this alias for the boot stack property.

```text
--defsym=Cosmos_Kernel_Core_Cosmos_Kernel_Core_Bridge_BootNative__f__StackTop_k__BackingField=g_bootStackTop
```

### Incremental builds

[Native field preparation](docs/articles/dev/build/ilc-build.md) caches each assembly's binding list, including empty lists. Unchanged assemblies skip Cecil processing. Changing the target framework, task binary or Cecil build invalidates the cache.

In 32 local x64 .NET 11 Debug publishes of HelloWorld, the median time spent in `PrepareNativeFields` fell from 327 to 32 ms on unchanged builds and from 309 to 46 ms after editing the kernel. Clean preparation rose from 250 to 291 ms. These measurements compare the same experiment before and after caching. The repeat builds reused all 203 assemblies and the edit builds reused 202.

## Benefits

- Simple loads, stores and address calculations need no handwritten native accessor or managed import declaration.
- The C# API can expose a getter, a writable auto-property, or a field for `ref` and pointer access. Both attributes also support an explicit `[field: ...]` target on auto-properties.
- Multiple fields in one class can refer to unrelated locations. Shared C# declarations work across architectures when the native symbol contracts match.

## Costs and failure modes

**The build depends on ILC internals.** Assembly names normally distinguish identical namespaces, types and fields in different assemblies. The field separator changed from `__` in .NET 10 to `__f_` in .NET 11. ILC also disambiguates names that sanitize identically, such as `Driver.A` and `Driver_A`. The task rejects duplicate aliases it detects but does not reproduce all of ILC's collision handling. Even an assembly without bindings can affect the final name.

**A successful link is insufficient evidence.** LLD accepts an alias for an unused name. If the task predicts the wrong name, the code can still reference the placeholder. A stronger design would obtain names directly from ILC or verify emitted `FieldRvaData` entries against the response file before linking.

**The caller owns memory safety.** The native storage must match the declared width, alignment, lifetime and access permissions. A setter can write to read-only memory and fault. Getter-only access provides no synchronization. Volatile fields retain C# volatile semantics. The target must also be reachable by the generated instructions, typically within ±2 GiB on x64 or ±4 GiB on ARM64.

**The compiler runs before final placement.** ILC can fold comparisons between distinct static fields before LLD assigns addresses. The Memory test passes pointers to a non-inlined method to check their final relationship. The tests do not establish that arbitrary aliasing is safe.

### Supported declarations

Use mutable static fields or static auto-properties on non-generic types without static constructors or field initializers. Apply one binding per field or property. Use C-style identifiers for native symbols.

Supported storage includes primitive integers, native integers, floating-point values, booleans, characters and unmanaged pointers. Managed references, structs, thread statics, constants and explicitly readonly fields are unsupported.

## Run the native access benchmarks

Run `make setup` in the devcontainer after switching to this branch. This runs [postCreateCommand.sh](.devcontainer/postCreateCommand.sh), which clears build artifacts and cached Cosmos packages, rebuilds the SDK and updates the version in `global.json`. Save any benchmark results under `artifacts/` first. An older ILC package can produce a kernel that hangs during managed module initialization.

Each benchmark kernel compares a native C accessor imported with `SuppressGCTransition` against a volatile static field bound to the same storage. [NativeReads](tests/Kernels/Cosmos.Kernel.Tests.NativeReads/Kernel.cs) sums one machine word per iteration. [NativeWrites](tests/Kernels/Cosmos.Kernel.Tests.NativeWrites/Kernel.cs) writes a flag and stack pointer to scratch storage in the same order as the scheduler.

[NativePackets](tests/Kernels/Cosmos.Kernel.Tests.NativePackets/Kernel.cs) measures the effect of replacing two calls in a packet processing loop. It reads a native receive cursor, checks IPv4 header lengths and checksums, filters for UDP, counts payload bytes and advances the cursor. The same C# parser runs in both paths. Only the cursor access changes.

The kernel replays a prebuilt ring of 64 packets. Each pass accepts 48 UDP packets, filters out eight TCP packets and drops eight corrupt headers. A sample must advance the cursor one million times and count exactly 49,875,000 payload bytes. The timing includes parsing and queue bookkeeping. It excludes packet generation, NIC transfers, interrupts from a real device and the rest of the network stack.

Run from the repository root. Use `ARCH=arm64` or `FRAMEWORK=net10.0` for the other configurations. Each successful benchmark prints a comparison in the terminal and appends a timestamped result to **`benchmark-results.html`** in the working directory. Open the file in a browser and refresh it after a run. The report keeps earlier runs when the runner replaces `uart-output.log`. Rename the report to start a fresh history.

```sh
for kernel in NativeReads NativeWrites NativePackets; do
    make test KERNEL="$kernel" ARCH=x64 FRAMEWORK=net11.0 TIMEOUT=180 || break
done
```

The [timing harness](tests/NativeBenchmarks/Benchmark.cs) warms up both paths, alternates their order and reports the median of 11 samples per path. Each sample runs one million iterations. The tests check the values and timer progress. They impose no performance threshold.

- Divide `speedup_x1000` by 1,000 for the trampoline-to-direct time ratio. A value of 1,500 means the direct loop ran 1.5 times as fast.
- For nanoseconds per iteration, calculate `ticks × 1,000,000,000 / frequency_hz / iterations` using either median tick count. One write iteration covers both stores.

These are hot-loop throughput measurements. They include loop overhead and any interrupts during the sample. ARM64 C# volatile accesses also provide stronger ordering than plain C volatile accesses. QEMU translation can greatly amplify call overhead. Repeat on the target hardware before estimating real CPU savings or drawing conclusions about full context switches.

## Compare two kernel builds

Run this in the Linux devcontainer with the submodules initialized and the Cosmos QEMU tools installed.

```sh
make benchmark-compare BASE=gen3 ARCH=x64
```

`BASE` names a local Git revision. For a comparison against the latest CosmosOS code, fetch its remote first. Use the remote name for CosmosOS/Cosmos in your clone.

```sh
git fetch upstream gen3
make benchmark-compare BASE=upstream/gen3 ARCH=x64 FRAMEWORK=net11.0 RUNS=12 COUNT_RUNS=3
```

The [comparison runner](tests/NativeBenchmarks/compare.py) creates temporary detached worktrees and runs each revision's post-create script with a separate home, package feed and Cosmos cache. Use trusted revisions only. Setup requires network access and can take several minutes. The two revisions must use the installed runtime and uACPI submodule commits.

The current side includes tracked edits under `src/`, `tests/`, `Directory.Build.props` and `Directory.Build.targets`. Stage new files before running. A suffix after the current commit identifies the patch by hash. The script installs the same [workload](tests/NativeBenchmarks/BranchWorkload.cs) in both worktrees. The baseline uses native queue accessors and the experiment uses direct bindings. Other workloads use identical C# on both sides. Choose the branch point as the baseline to exclude unrelated upstream changes.

### Reading the comparison report

Open `benchmark-results.html` in a browser. Each run appends two tables. The runner keeps the raw samples and summary statistics in `artifacts/benchmark-compare/<timestamp>/samples.json` alongside the build logs and guest serial output.

- **Time and file size.** By default, `RUNS=12` boots each Debug image 12 times with alternating order. Boot time runs from launching QEMU to the first marker in `BeforeRun`, including firmware and the bootloader. Other times use the guest stopwatch after a warm-up. Handoffs include worker startup, yielding and joining. Interface calls exercise warmed dispatch. ELF size includes the benchmark.
- **Guest instructions.** By default, `COUNT_RUNS=3` adds three separate boots per image with a [QEMU plugin](tests/NativeBenchmarks/instructions.c). The plugin counts guest instructions dispatched between two markers around each measured workload on one virtual CPU. Counts include stopwatch calls, marker overhead and interrupts in that window. They exclude warm-up, firmware and the time spent printing results. The runner discards timings from instrumented boots. These counts measure guest work and do not predict hardware cycles or wall time.
- **Spread.** Each column shows the median, sample standard deviation (SD) and nearest-rank 10th and 90th percentiles. The last two describe the middle of the observed distribution. With three samples they are the minimum and maximum.
- **Paired change.** For each boot pair the runner computes `current / base - 1` and reports the median of those changes. It can differ from the ratio of the two displayed medians. Negative values mean shorter time, fewer instructions or a smaller ELF.
- **Uncertainty.** The confidence interval uses the binomial sign test for a median, with at least 95% coverage under independent, identically distributed pairs. Fewer than six pairs cannot provide a finite two-sided interval with that coverage. A dash also appears for fixed file sizes. Green and orange highlight intervals wholly below and above zero. Treat intervals that cross zero as inconclusive. Host load and emulation can affect repeated boots, and the intervals apply to individual workloads.

Instruction counting uses the bundled QEMU 10.2 plugin API v5, a host C compiler (`cc`) and `nm`. Use `COUNT_RUNS=0` to skip the plugin or increase it to 12 for instruction count intervals too. A comparison with default settings boots 30 guests in total.

## Functional validation

The [Memory kernel](tests/Kernels/Cosmos.Kernel.Tests.Memory/Kernel.cs) contains the focused test `Memory_NativeFields`. It binds one field to `__kernel_start` and another to the image base plus eight. It checks their actual addresses and compares two getter-only properties against direct pointer reads at those locations.

The local QEMU run covered the 23 functional suites on both architectures and frameworks using isolated packages. Counts include repeated tests across device profiles and exclude the three benchmark kernels.

| Architecture | Framework | Suites passed | Tests passed | Skipped | Failed |
| --- | --- | ---: | ---: | ---: | ---: |
| x64 | .NET 10 | 23/23 | 2,334 | 302 | 0 |
| x64 | .NET 11 | 23/23 | 2,334 | 302 | 0 |
| ARM64 | .NET 10 | 23/23 | 4,478 | 783 | 0 |
| ARM64 | .NET 11 | 23/23 | 4,478 | 783 | 0 |
| **Total** | | **92/92** | **13,624** | **2,170** | **0** |

All 44 analyzer tests passed. ELF checks across the 92 kernels found no mismatches for emitted bindings. After fixing stale debug symbols during framework switches, the Runtime and Memory suites also passed with freshly packaged builds on both architectures and frameworks.

When changing ILC versions, rebuild the branch's build tasks and kernel packages, run the Memory kernel on both architectures, then compare the ILC map, generated aliases and final ELF symbol addresses. Account for fields trimmed by ILC. See the [ILC build notes](docs/articles/dev/build/ilc-build.md) and [kernel test workflow](.github/workflows/kernel-test-run.yml) for the build and test setup.
