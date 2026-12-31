// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>Addresses shared with the architecture-specific dispatch stub.</summary>
internal static unsafe class InterfaceDispatchNative
{
    [NativeSymbol("g_interfaceDispatchCache")]
    private static byte s_cache;

    internal static void* Cache => Unsafe.AsPointer(ref s_cache);

#if !NET11_0_OR_GREATER
    [NativeSymbol("RhpInitialDynamicInterfaceDispatch")]
    private static byte s_initialDispatch;

    internal static nuint InitialDispatch => (nuint)Unsafe.AsPointer(ref s_initialDispatch);
#endif
}
