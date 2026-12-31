// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.InteropServices;
using Cosmos.Build.API.Attributes;
using Cosmos.TestRunner.Framework;

namespace Cosmos.Kernel.Tests.NativeBenchmarks;

public partial class Kernel
{
    private const string Name = "NativeReads";
    private const nuint Expected = 7 * Iterations;

    [NativeSymbol("bench_value")]
    private static volatile nuint s_value;

    [LibraryImport("*", EntryPoint = "bench_read")]
    [SuppressGCTransition]
    private static partial nuint Read();

    private static void Validate()
    {
        Assert.True(s_value == 7 && Read() == 7, "Both paths must read the native initializer");
    }

    private static nuint Trampoline()
    {
        nuint sum = 0;
        for (int i = 0; i < Iterations; i++)
        {
            sum += Read();
        }
        return sum;
    }

    private static nuint Direct()
    {
        nuint sum = 0;
        for (int i = 0; i < Iterations; i++)
        {
            sum += s_value;
        }
        return sum;
    }
}
