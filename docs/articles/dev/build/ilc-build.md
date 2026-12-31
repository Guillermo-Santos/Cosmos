## Overview

`Cosmos.ilc.Build` integrates the native AOT [ILCompiler](https://github.com/dotnet/runtime/blob/main/docs/design/coreclr/botr/ilc-architecture.md) into the MSBuild pipeline. It consumes patched assemblies emitted by [`Cosmos.Build.Patcher`](https://github.com/CosmosOS/Cosmos/blob/gen3/src/Cosmos.Build.Patcher) and transforms them into native object files later linked with platform libraries for CosmosOS.

---

## Flow chart

```mermaid
flowchart TD
    A[ResolveIlcToolsPath] --> B[WriteIlcRsp]
    B --> C[CompileWithIlc]
    C --> D[Native binary]
```

---

## Parameters

| Name | Description | Default |
| --- | --- | --- |
| `IlcToolsPath` | Path to the `ilc` executable, resolved from the host compiler pack when unset. | auto-resolved |
| `IlcIntermediateOutputPath` | Directory where `.ilc.rsp` and `.o` files are written. | `$(IntermediateOutputPath)/cosmos/native/` |
| `IlcSystemModule` | System module used as ILCompiler entry point. | `System.Private.CoreLib` |
| `UnmanagedEntryPointsAssembly` | Assemblies whose methods are exported via `--generateunmanagedentrypoints`. | `Cosmos.Kernel.Runtime` |

---

## Tasks

| Task | Description | Depends On |
| --- | --- | --- |
| `ResolveIlcToolsPath` | Resolves the host ILCompiler pack only when `IlcToolsPath` is unset. | `ResolvePackageAssets` |
| `WriteIlcRsp` | Produces the ILCompiler response file listing inputs, references, and options. | `ResolveIlcToolsPath` |
| `CheckIlcCache` | Hashes the inputs, the references and the response file and compares the hash with the one of the last compilation. | `WriteIlcRsp` |
| `CompileWithIlc` | Runs `ilc` using the response file to emit a native object file, unless `CheckIlcCache` found the object up to date. | `WriteIlcRsp`, `CheckIlcCache` |

---

## Detailed workflow

1. **ResolveIlcToolsPath** resolves the host `Microsoft.DotNet.ILCompiler` pack and sets `IlcToolsPath` only when that property is unset.
2. **WriteIlcRsp** creates `$(IlcIntermediateOutputPath)$(AssemblyName).ilc.rsp`, gathering patched assemblies from `$(IntermediateOutputPath)/cosmos`, references from `cosmos/ref`, and ILCompiler options such as `--runtimeknob` and `--feature` flags.
3. **CheckIlcCache** computes one SHA-256 over the input assemblies, the reference assemblies and the response file, and compares it with `.ilc-hash` from the last compilation. The response file is part of the key on purpose: a feature switch flipped in the kernel's `.csproj` changes no assembly, only the `--runtimeknob` arguments in the response file, and a key over the assemblies alone would keep the object compiled for the old value.
4. **CompileWithIlc** executes `ilc` with the generated response file, producing `$(AssemblyName).o` in `$(IlcIntermediateOutputPath)`, and writes the new hash. When the hash matched, the step is skipped and the log says `ILC cache hit`.
5. The native binary is ready for further packaging, such as bootloader integration.

---

## Outputs

- Response file: `$(IntermediateOutputPath)/cosmos/native/$(AssemblyName).ilc.rsp` listing inputs, references, and ILCompiler options.
- Native object: `$(IntermediateOutputPath)/cosmos/native/$(AssemblyName).o` produced by `CompileWithIlc` for linking.
- Cache key: `$(IntermediateOutputPath)/cosmos/native/.ilc-hash`, the hash of the inputs the object was compiled from.

Notes:
- Reference assemblies resolved by ILC are located under `$(IntermediateOutputPath)/cosmos/ref/` and come from the Patcher step.

---

## Related components

- [`Cosmos.Build.Ilc`](https://github.com/CosmosOS/Cosmos/blob/gen3/src/Cosmos.Build.Ilc)
- [`Cosmos.Build.Patcher`](https://github.com/CosmosOS/Cosmos/blob/gen3/src/Cosmos.Build.Patcher)
- [`Cosmos.Patcher`](https://github.com/CosmosOS/Cosmos/blob/gen3/src/Cosmos.Patcher)

## Binding static fields to native storage

Use `Cosmos.Build.API.Attributes` to bind ordinary C# statics to a linker symbol
or a fixed kernel virtual address. Multiple fields can share a declaring type.

```csharp
using Cosmos.Build.API.Attributes;

internal static class Image
{
    [NativeSymbol("__kernel_start")]
    public static byte Start;

    [NativeAddress(0xFFFF_FFFF_8000_0008)]
    public static byte OffsetByte;
}
```

Reading `Image.Start` loads the first byte at the symbol. To obtain the address
itself, use `fixed (byte* p = &Image.Start)` in unsafe code. A pointer-typed
field loads a pointer stored at the bound address. Only write to writable
storage. Both addresses in this example are in kernel code.

For value access, apply either attribute directly to a static auto-property.
The build task binds its compiler-generated backing field. An explicit
`field:` target works too. Use only one binding per property.

```csharp
[NativeSymbol("device_status")]
public static uint Status { get; }

[field: NativeAddress(0xFFFF_FFFF_8020_1000)]
public static uint Control { get; set; }
```

Use `{ get; }` for read-only access from C#. Native code can still change
the value. The getter and any setter must be automatic. Use a field when
you need a pointer or a `ref` to the storage.

Declare mutable static fields or static auto-properties in a non-generic type
without field initializers or a static constructor. Supported storage includes primitive integers, native
integers, floating-point values, booleans, characters and unmanaged pointers.
Volatile fields retain their C# access semantics. Thread statics, managed
references and structs are unsupported. Use C-style identifiers for symbols.
Follow the usual `s_camelCase` convention for private and internal static fields.
For linker boundaries, keep the storage private and expose a pointer property
as in [`EhFrameNative`](https://github.com/CosmosOS/Cosmos/blob/gen3/src/Cosmos.Kernel.Core/Bridge/Import/EhFrameNative.cs).

The caller supplies correctly aligned, mapped storage of the right size.
`NativeAddress` does not map physical memory. Targets must be reachable by
the generated instructions, typically within ±2 GiB on x64 or ±4 GiB on
ARM64. NativeAOT can optimize comparisons between distinct static fields
before linking. Pass pointers to a non-inlined method when checking their
final relative addresses, as in the Memory kernel's `TestNativeFields`.

During `WriteIlcRsp`, `PrepareNativeFields` writes copies of affected assemblies
under `cosmos/native/bindings/`. A FieldRVA placeholder gives each field an
independent relocation. The task uses NativeAOT's field naming convention to
generate `--defsym` arguments in `cosmos/native/<assembly>.bindings.rsp`.
The linker cache includes this file.

A per-assembly `.dll.cache` file records whether the assembly uses bindings and
stores its aliases. The task hashes input DLL contents and tracks the target
framework, task build and Cecil build. For bound assemblies it also checks
the prepared DLL, source and output PDBs, and alias list. A missing or damaged
output triggers preparation of just that assembly. On every build the task
merges aliases from the current inputs and checks for duplicate names, so
removing a reference also removes its linker arguments.

When updating ILC, check the generated
names against the `FieldRvaData` entries in the ILC map and run the Memory
kernel on both architectures.
