using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;
using Cosmos.Kernel.Core.Bridge;

namespace Cosmos.Kernel.Core.X64.Bridge;

/// <summary>
/// x64-specific ACPI MADT import (APIC / I/O APIC / ISO discovery).
/// </summary>
internal static unsafe class AcpiMadtNative
{
    [NativeSymbol("g_madt_info")]
    private static byte s_info;

    internal static void* GetMadtInfo() => AcpiMcfgNative.Initialized != 0 ? Unsafe.AsPointer(ref s_info) : null;
}
