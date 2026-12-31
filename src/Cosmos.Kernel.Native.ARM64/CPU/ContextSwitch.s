// ARM64 Context Switch Support
// Functions for preemptive multithreading on ARM64

.global _native_get_sp
.global _context_switch_target_sp
.global _context_switch_is_new_thread
.global _temp_is_new_thread

.section .bss

// Per-CPU context switch target SP (0 = no switch, non-zero = switch to this SP)
// For SMP, this would be per-CPU, but for now single-CPU
.balign 8
_context_switch_target_sp:
    .quad 0

// Flag indicating if the target thread is NEW (1) or RESUMED (0)
// NEW threads need SP loaded and branch to entry point
// RESUMED threads use eret
.balign 8
_context_switch_is_new_thread:
    .quad 0

// Temporary storage for is_new_thread flag during restore
.balign 8
_temp_is_new_thread:
    .quad 0

.section .text

// nuint _native_get_sp(void)
// Gets the current SP value
.balign 4
_native_get_sp:
    mov     x0, sp
    ret
