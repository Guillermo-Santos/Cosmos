using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cosmos.Build.API.Attributes;

namespace Cosmos.Kernel.Core.X64.Bridge;

internal static unsafe partial class IdtNative
{
    [LibraryImport("*", EntryPoint = "_native_x64_load_idt")]
    [SuppressGCTransition]
    public static partial void LoadIdt(void* ptr);

    [LibraryImport("*", EntryPoint = "_native_x64_get_code_selector")]
    [SuppressGCTransition]
    public static partial ulong GetCurrentCodeSelector();

    [NativeSymbol("_native_x64_irq_table")]
    private static nint s_irqTable;

    internal static nint GetIrqStub(int index) => Unsafe.Add(ref s_irqTable, index);

    // Only valid during the exception that pushed this error code.
    [NativeSymbol("_irq_last_error_code")]
    internal static ulong LastErrorCode { get; }
}
