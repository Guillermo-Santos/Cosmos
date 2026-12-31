// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.InteropServices;
using Cosmos.Build.API.Attributes;
using Cosmos.TestRunner.Framework;

namespace Cosmos.Kernel.Tests.NativeBenchmarks;

public partial class Kernel
{
    private const string Name = "NativeWrites";
    private const nuint Expected = Iterations;

    // Mirror the scheduler's flag and stack pointer without touching live state.
    [NativeSymbol("bench_flag")]
    private static volatile nuint s_flag;

    [NativeSymbol("bench_sp")]
    private static volatile nuint s_sp;

    [LibraryImport("*", EntryPoint = "bench_set_flag")]
    [SuppressGCTransition]
    private static partial void SetFlag(nuint value);

    [LibraryImport("*", EntryPoint = "bench_set_sp")]
    [SuppressGCTransition]
    private static partial void SetSp(nuint value);

    private static void Validate()
    {
        SetFlag(0);
        SetSp(42);
        Assert.True(s_flag == 0 && s_sp == 42, "Both paths must share the same storage");
    }

    private static nuint Trampoline()
    {
        for (nuint i = 0; i < Iterations; i++)
        {
            SetFlag(i & 1);
            SetSp(i);
        }
        return s_flag == 1 && s_sp == Iterations - 1 ? Expected : 0;
    }

    private static nuint Direct()
    {
        for (nuint i = 0; i < Iterations; i++)
        {
            s_flag = i & 1;
            s_sp = i;
        }
        return s_flag == 1 && s_sp == Iterations - 1 ? Expected : 0;
    }
}
