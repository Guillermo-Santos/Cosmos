// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.CompilerServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>Boot state recorded by kmain and the linker.</summary>
internal static unsafe class BootNative
{
    [NativeSymbol("g_bootStackTop")]
    internal static nuint StackTop { get; }

    [NativeSymbol("__Modules_start")]
    private static nint s_modulesStart;

    [NativeSymbol("__Modules_end")]
    private static nint s_modulesEnd;

    internal static nint* ModulesStart => (nint*)Unsafe.AsPointer(ref s_modulesStart);

    internal static nint* ModulesEnd => (nint*)Unsafe.AsPointer(ref s_modulesEnd);
}
