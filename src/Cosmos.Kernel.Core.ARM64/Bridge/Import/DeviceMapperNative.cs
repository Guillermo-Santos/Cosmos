using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.ARM64.Bridge;

internal static partial class DeviceMapperNative
{
    [LibraryImport("*", EntryPoint = "_native_arm64_read_ttbr1_el1")]
    [SuppressGCTransition]
    public static partial ulong ReadTtbr1();

    [LibraryImport("*", EntryPoint = "_native_arm64_read_mair_el1")]
    [SuppressGCTransition]
    public static partial ulong ReadMair();

    [LibraryImport("*", EntryPoint = "_native_arm64_tlbi_vale1")]
    [SuppressGCTransition]
    public static partial void FlushTlb(ulong vaShifted);

    [LibraryImport("*", EntryPoint = "_native_arm64_va_to_pa")]
    [SuppressGCTransition]
    public static partial ulong VirtToPhys(ulong va);

    [NativeSymbol("spare_l2_table")]
    private static ulong s_spareL2Table;

    internal static unsafe ulong* SpareL2Table => (ulong*)Unsafe.AsPointer(ref s_spareL2Table);

    [LibraryImport("*", EntryPoint = "_native_arm64_dsb_isb")]
    [SuppressGCTransition]
    public static partial void DsbIsb();
}
