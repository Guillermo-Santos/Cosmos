// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.InteropServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.Bridge;

/// <summary>
/// Native imports for the low-level context switch primitives.
/// Symbols are unified across architectures: Cosmos.Kernel.Native.X64
/// (Interrupts.s) and Cosmos.Kernel.Native.ARM64 (ContextSwitch.s) both
/// export the same names, so no arch gating is needed here.
/// </summary>
internal static unsafe partial class ContextSwitchNative
{
    // The interrupt return path consumes these words and clears them after a switch.
    [NativeSymbol("_context_switch_target_sp")]
    internal static volatile nuint s_targetSp;

    [NativeSymbol("_context_switch_is_new_thread")]
    internal static volatile nuint s_isNewThread;

    [LibraryImport("*", EntryPoint = "_native_get_sp")]
    [SuppressGCTransition]
    public static partial nuint GetSp();

    /// <summary>
    /// Captures the calling frame's callee-saved registers + stack pointer into the supplied
    /// <c>REGDISPLAY</c> and returns the caller's return address (IP). Used by the precise GC
    /// stack scan to bootstrap a per-frame walk of the GC-triggering thread (issue #346).
    /// </summary>
    [LibraryImport("*", EntryPoint = "_native_capture_regdisplay")]
    [SuppressGCTransition]
    public static partial nuint CaptureRegDisplay(void* regDisplay);
}
