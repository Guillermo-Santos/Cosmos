// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

volatile __UINTPTR_TYPE__ bench_flag;
volatile __UINTPTR_TYPE__ bench_sp;

void bench_set_flag(__UINTPTR_TYPE__ value)
{
    bench_flag = value;
}

void bench_set_sp(__UINTPTR_TYPE__ value)
{
    bench_sp = value;
}
