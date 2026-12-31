using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>
/// Architecture-neutral ACPI MCFG import (PCI ECAM discovery).
/// MADT lives in Cosmos.Kernel.Core.X64/Bridge/Import/AcpiMadtNative.cs;
/// GIC info lives in Cosmos.Kernel.Core.ARM64/Bridge/Import/AcpiGicNative.cs.
/// </summary>
internal static unsafe class AcpiMcfgNative
{
    [NativeSymbol("g_acpi_initialized")]
    internal static byte Initialized { get; }

    [NativeSymbol("g_mcfg_info")]
    private static byte s_info;

    internal static void* GetMcfgInfo() => Initialized != 0 ? Unsafe.AsPointer(ref s_info) : null;
}
