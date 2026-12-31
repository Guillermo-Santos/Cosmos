// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

// QEMU 10.2 plugin ABI v5. The Cosmos QEMU bundle exports these functions
// but ships without development headers. Only the inline counter crosses
// the ABI by value. All other QEMU objects are opaque.
#include <inttypes.h>
#include <stdio.h>

int qemu_plugin_version = 5;
typedef struct {
    void *score;
    size_t offset;
} counter_t;

extern void *qemu_plugin_scoreboard_new(size_t);
extern uint64_t qemu_plugin_u64_get(counter_t, unsigned int);
extern void qemu_plugin_register_vcpu_tb_trans_cb(uint64_t, void (*)(uint64_t, void *));
extern size_t qemu_plugin_tb_n_insns(const void *);
extern void *qemu_plugin_tb_get_insn(const void *, size_t);
extern uint64_t qemu_plugin_insn_vaddr(const void *);
extern void qemu_plugin_register_vcpu_insn_exec_inline_per_vcpu(void *, int, counter_t, uint64_t);
extern void qemu_plugin_register_vcpu_insn_exec_cb(void *, void (*)(unsigned int, void *), int, void *);

static counter_t instructions;
static uint64_t begin_pc, end_pc, start;

// The benchmark launches one vCPU. Call back into C only at the two markers.
static void marker(unsigned int cpu, void *begin)
{
    uint64_t current = qemu_plugin_u64_get(instructions, cpu);
    if (begin) {
        start = current;
    } else {
        fprintf(stderr, "[GuestInstructions] %" PRIu64 "\n", current - start);
    }
}

static void translate(uint64_t id, void *block)
{
    (void)id;
    size_t length = qemu_plugin_tb_n_insns(block);
    for (size_t i = 0; i < length; i++) {
        void *insn = qemu_plugin_tb_get_insn(block, i);
        uint64_t pc = qemu_plugin_insn_vaddr(insn);
        // QEMU_PLUGIN_INLINE_ADD_U64 and QEMU_PLUGIN_CB_NO_REGS are both 0.
        qemu_plugin_register_vcpu_insn_exec_inline_per_vcpu(insn, 0, instructions, 1);
        if (pc == begin_pc || pc == end_pc) {
            qemu_plugin_register_vcpu_insn_exec_cb(insn, marker, 0, pc == begin_pc ? &start : NULL);
        }
    }
}

int qemu_plugin_install(uint64_t id, const void *info, int argc, char **argv)
{
    (void)info;
    if (argc != 2) {
        return -1;
    }
    if (sscanf(argv[0], "begin=%" SCNx64, &begin_pc) != 1 ||
        sscanf(argv[1], "end=%" SCNx64, &end_pc) != 1 || begin_pc == end_pc) {
        return -1;
    }
    instructions.score = qemu_plugin_scoreboard_new(sizeof(uint64_t));
    qemu_plugin_register_vcpu_tb_trans_cb(id, translate);
    return 0;
}
