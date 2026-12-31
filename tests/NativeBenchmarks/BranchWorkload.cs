// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.TestRunner.Framework;

namespace Cosmos.Kernel.Tests.NativeBenchmarks;

// The comparison builds this harness in place of Benchmark.cs in each isolated checkout.
public partial class Kernel : Cosmos.Kernel.System.Kernel
{
    private const int Iterations = 1_000_000;
    private const int Rounds = 256;
    private static volatile int s_turn;
    private static int s_completed;

    protected override void BeforeRun()
    {
        Log.WriteString("\n[BranchReady]\n");
        Measure("threads", Threads, 16);
        Measure("handoffs", PingPong, 2 * Rounds);
        Measure("dispatch", Dispatch, Iterations);
        Measure("exceptions", Exceptions, 128);
        Validate();
#if GEN3_BASE
        Measure("packets", Trampoline, Expected);
#else
        Measure("packets", Direct, Expected);
#endif
        Log.WriteString(Assert.Failed ? "\n[BranchFailed]\n" : "\n[BranchDone]\n");
    }

    // The QEMU plugin resolves these two entry points in each ELF.
    // Keep both calls outside the timed interval.
    private static volatile int s_marker;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BeginCount() => s_marker = 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EndCount() => s_marker = 0;

    private static void Measure(string name, Func<nuint> workload, nuint expected)
    {
        Assert.True(workload() == expected, "Warm-up failed");
        if (name == "packets")
        {
            Validate();
        }
        BeginCount();
        long start = Stopwatch.GetTimestamp();
        nuint result = workload();
        long elapsed = Stopwatch.GetTimestamp() - start;
        EndCount();
        Assert.True(result == expected && s_marker == 0 && elapsed > 0, "Invalid measurement");
        Log.WriteString("\n[BranchTime] " + name + " ");
        Log.WriteNumber(elapsed);
        Log.WriteString(" ");
        Log.WriteNumber(Stopwatch.Frequency);
        Log.WriteString("\n");
    }

    private static nuint Threads()
    {
        s_completed = 0;
        for (int i = 0; i < 16; i++)
        {
            Thread worker = new(static () => s_completed++);
            worker.Start();
            worker.Join();
        }
        return (nuint)s_completed;
    }

    private static nuint PingPong()
    {
        s_turn = 0;
        Thread worker = new(static () =>
        {
            for (int i = 1; i < 2 * Rounds; i += 2)
            {
                while (s_turn != i)
                {
                    Thread.Yield();
                }
                s_turn = i + 1;
            }
        });
        worker.Start();
        for (int i = 0; i < 2 * Rounds; i += 2)
        {
            s_turn = i + 1;
            while (s_turn != i + 2)
            {
                Thread.Yield();
            }
        }
        worker.Join();
        return (nuint)s_turn;
    }

    // A private interface with few implementations gets devirtualized by ILC.
    // IDisposable has many implementations in the kernel. Count the calls
    // on a reusable, allocation-free receiver and verify the final count.
    private sealed class Counter : IDisposable
    {
        public nuint Calls { get; private set; }

        public void Dispose() => Calls++;
    }

    private static nuint Dispatch()
    {
        Counter counter = new();
        Count(counter);
        return counter.Calls;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Count(IDisposable receiver)
    {
        for (int i = 0; i < Iterations; i++)
        {
            receiver.Dispose();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new InvalidOperationException();

    private static nuint Exceptions()
    {
        nuint caught = 0;
        for (int i = 0; i < 128; i++)
        {
            try
            {
                Throw();
            }
            catch (InvalidOperationException)
            {
                caught++;
            }
        }
        return caught;
    }

    protected override void Run() => Stop();
}
