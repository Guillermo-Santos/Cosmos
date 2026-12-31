// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>Linker section boundaries. Only take their addresses, including for empty sections.</summary>
internal static unsafe class EhFrameNative
{
    [NativeSymbol("__eh_frame_start")]
    private static byte s_start;

    [NativeSymbol("__eh_frame_end")]
    private static byte s_end;

    [NativeSymbol("__eh_frame_hdr_start")]
    private static byte s_headerStart;

    [NativeSymbol("__eh_frame_hdr_end")]
    private static byte s_headerEnd;

    internal static byte* Start => (byte*)Unsafe.AsPointer(ref s_start);

    internal static byte* End => (byte*)Unsafe.AsPointer(ref s_end);

    internal static byte* HeaderStart => (byte*)Unsafe.AsPointer(ref s_headerStart);

    internal static byte* HeaderEnd => (byte*)Unsafe.AsPointer(ref s_headerEnd);
}
