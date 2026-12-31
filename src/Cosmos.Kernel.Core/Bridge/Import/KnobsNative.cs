using System.Runtime;
using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>The AppContext data emitted by NativeAOT.</summary>
internal static unsafe class KnobsNative
{
    [NativeSymbol("g_compilerEmbeddedKnobsBlob")]
    private static uint s_count;

    [RuntimeExport("RhGetKnobValues")]
    internal static uint GetKnobValues(out byte** keys, out byte** values)
    {
        // A 32-bit count followed by pointer-aligned arrays of keys and values.
        uint count = s_count;
        keys = (byte**)Unsafe.AsPointer(ref s_count) + 1;
        values = keys + count;
        return count;
    }
}
