// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

volatile unsigned int bench_rx_consumer;

unsigned int bench_rx_read(void)
{
    return bench_rx_consumer;
}

void bench_rx_ack(unsigned int next)
{
    bench_rx_consumer = next;
}
