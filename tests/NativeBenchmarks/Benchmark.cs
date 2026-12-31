// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System;
using System.Diagnostics;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.TestRunner.Framework;
using TR = Cosmos.TestRunner.Framework.TestRunner;

namespace Cosmos.Kernel.Tests.NativeBenchmarks;

public partial class Kernel : Cosmos.Kernel.System.Kernel
{
    private const int Iterations = 1_000_000;
    private const int Samples = 11;

    protected override void BeforeRun()
    {
        TR.Start(Name, expectedTests: 1);
        TR.Run(Name, Benchmark);
        TR.Finish();
    }

    private static long Measure(Func<nuint> run)
    {
        Validate();
        long start = Stopwatch.GetTimestamp();
        nuint result = run();
        long elapsed = Stopwatch.GetTimestamp() - start;
        Assert.True(result == Expected, "Unexpected benchmark result");
        Assert.True(elapsed > 0, "Timer did not advance");
        return elapsed;
    }

    private static void Benchmark()
    {
        Func<nuint> native = Trampoline;
        Func<nuint> bound = Direct;
        long[] baseline = new long[Samples];
        long[] direct = new long[Samples];
        Measure(native);
        Measure(bound);
        for (int i = 0; i < Samples; i++)
        {
            if ((i & 1) == 0)
            {
                baseline[i] = Measure(native);
                direct[i] = Measure(bound);
            }
            else
            {
                direct[i] = Measure(bound);
                baseline[i] = Measure(native);
            }
        }

        Array.Sort(baseline);
        Array.Sort(direct);
        long before = baseline[Samples / 2];
        long after = direct[Samples / 2];
        Log.WriteString("[NativeBench] " + Name + " iterations=");
        Log.WriteNumber(Iterations);
        Log.WriteString(" samples=");
        Log.WriteNumber(Samples);
        Log.WriteString(" frequency_hz=");
        Log.WriteNumber(Stopwatch.Frequency);
        Log.WriteString(" trampoline_ticks=");
        Log.WriteNumber(before);
        Log.WriteString(" direct_ticks=");
        Log.WriteNumber(after);
        Log.WriteString(" speedup_x1000=");
        Log.WriteNumber(before * 1000 / after);
        Log.WriteString("\n");
    }

    protected override void Run() => Stop();

    protected override void AfterRun()
    {
        TR.Complete();
        Cosmos.Kernel.System.Power.Halt();
    }
}
