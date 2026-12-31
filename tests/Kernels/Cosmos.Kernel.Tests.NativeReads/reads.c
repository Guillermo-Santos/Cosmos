// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

volatile __UINTPTR_TYPE__ bench_value = 7;

__UINTPTR_TYPE__ bench_read(void)
{
    return bench_value;
}
