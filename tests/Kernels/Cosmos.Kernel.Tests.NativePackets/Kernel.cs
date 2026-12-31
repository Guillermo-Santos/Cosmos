// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Runtime.InteropServices;
#if !GEN3_BASE
using Cosmos.Build.API.Attributes;
#endif
using Cosmos.TestRunner.Framework;

namespace Cosmos.Kernel.Tests.NativeBenchmarks;

public partial class Kernel
{
    private const string Name = "NativePackets";
    private const int RingSize = 64;
    private const int SlotSize = 128;
    private const int HeaderSize = 20;

    // Each group of eight has six valid UDP packets, one TCP and one corrupt UDP.
    // Valid lengths per ring are 64..127 excluding indices 6 and 7 in each group.
    private const int PayloadBytesPerRing = 3192;
    private const nuint Expected = (Iterations / RingSize) * PayloadBytesPerRing;

#if !GEN3_BASE
    [NativeSymbol("bench_rx_consumer")]
    private static volatile uint s_consumer;
#endif

    [LibraryImport("*", EntryPoint = "bench_rx_read")]
    [SuppressGCTransition]
    private static partial uint ReadConsumer();

    [LibraryImport("*", EntryPoint = "bench_rx_ack")]
    [SuppressGCTransition]
    private static partial void Acknowledge(uint next);

    // Keep initialization separate from the type containing the bound field.
    private static class ReceiveRing
    {
        internal static readonly byte[] s_packets = BuildPackets();

        private static byte[] BuildPackets()
        {
            byte[] packets = new byte[RingSize * SlotSize];
            for (int i = 0; i < RingSize; i++)
            {
                int start = i * SlotSize;
                packets[start] = 0x45;
                packets[start + 3] = (byte)(64 + i);
                packets[start + 8] = 64;
                packets[start + 9] = (byte)(i % 8 == 6 ? 6 : 17);
                packets[start + 12] = 10;
                packets[start + 15] = 1;
                packets[start + 16] = 10;
                packets[start + 19] = 2;
                packets[start + 25] = (byte)(64 + i - HeaderSize);
                ushort checksum = HeaderChecksum(packets, start);
                packets[start + 10] = (byte)(checksum >> 8);
                packets[start + 11] = (byte)checksum;
                if (i % 8 == 7)
                {
                    packets[start + 8]--;
                }
            }
            return packets;
        }
    }

    private static void Validate()
    {
        Acknowledge(0);
        Assert.True(ReadConsumer() == 0, "Queue reset failed");
#if !GEN3_BASE
        Assert.True(s_consumer == 0, "Native cursor binding failed");
#endif
        Assert.True(ReceiveRing.s_packets.Length == RingSize * SlotSize, "Invalid receive ring");
    }

    private static ushort HeaderChecksum(byte[] packets, int start)
    {
        uint sum = 0;
        for (int i = start; i < start + HeaderSize; i += 2)
        {
            sum += (uint)((packets[i] << 8) | packets[i + 1]);
        }
        sum = (sum & 0xffff) + (sum >> 16);
        return (ushort)~((sum & 0xffff) + (sum >> 16));
    }

    private static uint ProcessPacket(byte[] packets, uint consumer)
    {
        int start = (int)(consumer % RingSize) * SlotSize;
        int length = (packets[start + 2] << 8) | packets[start + 3];
        if (packets[start] != 0x45 || length < HeaderSize + 8 || length > SlotSize ||
            HeaderChecksum(packets, start) != 0 || packets[start + 9] != 17)
        {
            return 0;
        }

        int udpLength = (packets[start + 24] << 8) | packets[start + 25];
        return udpLength == length - HeaderSize ? (uint)(udpLength - 8) : 0;
    }

    private static nuint Trampoline()
    {
        byte[] packets = ReceiveRing.s_packets;
        nuint bytes = 0;
        for (int i = 0; i < Iterations; i++)
        {
            uint consumer = ReadConsumer();
            bytes += ProcessPacket(packets, consumer);
            Acknowledge(consumer + 1);
        }
        return ReadConsumer() == Iterations ? bytes : 0;
    }

#if !GEN3_BASE
    private static nuint Direct()
    {
        byte[] packets = ReceiveRing.s_packets;
        nuint bytes = 0;
        for (int i = 0; i < Iterations; i++)
        {
            uint consumer = s_consumer;
            bytes += ProcessPacket(packets, consumer);
            s_consumer = consumer + 1;
        }
        return s_consumer == Iterations ? bytes : 0;
    }
#endif
}
