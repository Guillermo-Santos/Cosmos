using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;
using Cosmos.Kernel.Core.Bridge;

namespace Cosmos.Kernel.Core.ARM64.Bridge;

/// <summary>
/// ARM64-specific ACPI GIC discovery import (GICD / GICR / GICC addresses).
/// </summary>
internal static unsafe class AcpiGicNative
{
    [NativeSymbol("g_gic_info")]
    private static byte s_info;

    internal static void* GetGicInfo() => AcpiMcfgNative.Initialized != 0 ? Unsafe.AsPointer(ref s_info) : null;
}
