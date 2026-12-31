"""Build two isolated Cosmos SDKs and benchmark the same guest workload."""
import argparse
import contextlib
import datetime
import hashlib
import html
import json
import math
import os
from pathlib import Path
import re
import selectors
import shutil
import statistics
import subprocess
import tempfile
import time

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path.home() / ".cosmos/tools"
WORKLOAD = "Cosmos.Kernel.Tests.NativePackets"


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT).decode().strip()


def revision(ref):
    return git("rev-parse", "--verify", "--end-of-options", ref + "^{commit}")


def environment(folder):
    home = folder / "home"
    return dict(os.environ, HOME=str(home), DOTNET_CLI_HOME=str(home),
                NUGET_PACKAGES=str(home / ".nuget/packages"), NuGetAudit="false",
                DOTNET_CLI_USE_MSBUILD_SERVER="0", DOTNET_PROCESSOR_COUNT="6",
                PATH=str(home / ".dotnet/tools") + os.pathsep + os.environ["PATH"])


def run(folder, name, command, logs):
    log = logs / f"{folder.name}-{name}.log"
    print(f"{folder.name} · {name} ({log})", flush=True)
    with log.open("w") as output:
        result = subprocess.run(command, cwd=folder / "src", env=environment(folder),
                                stdout=output, stderr=subprocess.STDOUT)
    if result.returncode:
        raise RuntimeError(f"{name} failed. See {log}")


@contextlib.contextmanager
def checkout(folder, commit, patch, logs):
    source = folder / "src"
    folder.mkdir()
    git("worktree", "add", "--detach", str(source), commit)
    try:
        if patch:
            subprocess.run(["git", "apply", "--binary", "-"], cwd=source, input=patch, check=True)
        for path in ("dotnet/runtime", "src/Cosmos.Kernel.Native.MultiArch/ACPI/uacpi"):
            if git("-C", path, "rev-parse", "HEAD") != git("rev-parse", f"{commit}:{path}"):
                raise RuntimeError(f"Initialize {path} at the revision required by {commit}")
            # The bootstrapping script cleans obj directories under src.
            if path.startswith("src/"):
                shutil.copytree(ROOT / path, source / path, dirs_exist_ok=True, ignore=shutil.ignore_patterns(".git"))
            else:
                (source / path).rmdir()
                (source / path).symlink_to(ROOT / path)
        home = folder / "home"
        cache = home / ".nuget/packages"
        cache.mkdir(parents=True)
        (home / ".cosmos").mkdir()
        (home / ".cosmos/tools").symlink_to(TOOLS)
        # Reuse dependencies, but never expose the user's Cosmos packages to setup.
        for package in (Path.home() / ".nuget/packages").glob("*"):
            if not package.name.lower().startswith("cosmos."):
                (cache / package.name).symlink_to(package)
        run(folder, "setup", ["bash", ".devcontainer/postCreateCommand.sh"], logs)
        yield source
    finally:
        git("worktree", "remove", "--force", str(source))


def build(folder, arch, framework, logs):
    source = folder / "src"
    project = source / "tests/Kernels" / WORKLOAD
    project.mkdir(parents=True, exist_ok=True)
    for name in ("Kernel.cs", "queue.c", WORKLOAD + ".csproj", "Bootloader/limine.conf"):
        (project / name).parent.mkdir(exist_ok=True)
        shutil.copyfile(ROOT / "tests/Kernels" / WORKLOAD / name, project / name)
    harness = source / "tests/NativeBenchmarks"
    harness.mkdir(exist_ok=True)
    shutil.copyfile(ROOT / "tests/NativeBenchmarks/BranchWorkload.cs", harness / "Benchmark.cs")
    constants = "ARCH_" + arch.upper()
    if folder.name != "current":
        constants += "%3BGEN3_BASE"
    run(folder, "publish", ["dotnet", "publish", str(project / (WORKLOAD + ".csproj")),
        "-c", "Debug", "-r", "linux-" + arch, "-p:DefineConstants=" + constants,
        "-p:CosmosArch=" + arch, "-p:CosmosTestFramework=" + framework,
        "-o", str(folder / "out")], logs)


METRICS = {"boot": "QEMU launch to BeforeRun", "threads": "16 thread starts and joins",
           "handoffs": "512 thread handoffs", "dispatch": "1M interface calls",
           "exceptions": "128 throws and catches", "packets": "1M packets", "elf": "ELF size"}


def counter_plugin(folder, logs):
    image = folder / "out" / (WORKLOAD + ".elf")
    symbols = subprocess.check_output(["nm", image], text=True)
    addresses = []
    for name in ("BeginCount", "EndCount"):
        matches = re.findall(rf"^([0-9a-f]+) [tT] \S+_Kernel__{name}$", symbols, re.MULTILINE)
        if len(matches) != 1:
            raise RuntimeError(f"Expected one {name} marker in {image}")
        addresses.append(matches[0])
    return f"{logs / 'instructions.so'},begin={addresses[0]},end={addresses[1]}"


def measure(folder, arch, logs, index, plugin=None):
    image = folder / "out" / WORKLOAD
    iso = str(image) + ".iso"
    qemu = TOOLS / "qemu"
    if arch == "x64":
        command = [qemu / "qemu-system-x86_64", "-M", "q35", "-cpu", "max", "-cdrom", iso]
    else:
        command = [qemu / "qemu-system-aarch64", "-M", "virt,highmem=off,gic-version=3",
                   "-cpu", "cortex-a53", "-bios", qemu / "share/qemu/edk2-aarch64-code.fd",
                   "-drive", f"if=none,id=cd,file={iso},format=raw,readonly=on",
                   "-device", "virtio-scsi-pci", "-device", "scsi-cd,drive=cd,bootindex=0",
                   "-device", "ramfb"]
    command += ["-accel", "tcg", "-smp", "1", "-m", "1G", "-nic", "none", "-display", "none",
                "-serial", "stdio", "-monitor", "none", "-no-reboot"]
    if plugin:
        command += ["-plugin", plugin]
    log = logs / f"{folder.name}-{index}.uart"
    data = bytearray()
    values = {"elf": Path(str(image) + ".elf").stat().st_size}
    with log.open("wb") as output, selectors.DefaultSelector() as selector:
        start = time.monotonic()
        with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as guest:
            try:
                selector.register(guest.stdout, selectors.EVENT_READ)
                while selector.select(max(0, start + 90 - time.monotonic())):
                    chunk = os.read(guest.stdout.fileno(), 8192)
                    if not chunk:
                        break
                    data.extend(chunk)
                    output.write(chunk)
                    if "boot" not in values and b"[BranchReady]" in data:
                        values["boot"] = (time.monotonic() - start) * 1000
                    if b"[BranchDone]" in data or b"[BranchFailed]" in data:
                        break
            finally:
                guest.kill()
    timings = re.findall(rb"\[BranchTime\] (\w+) (\d+) (\d+)", data)
    for key, ticks, hz in timings:
        values[key.decode()] = int(ticks) * 1000 / int(hz)
    if b"[BranchDone]" not in data or values.keys() != METRICS.keys() or min(values.values()) <= 0:
        raise RuntimeError(f"Incomplete or failed guest benchmark. See {log}")
    if plugin:
        counts = [int(v) for v in re.findall(rb"\[GuestInstructions\] (\d+)", data)]
        if len(counts) != len(METRICS) - 2 or min(counts) <= 0:
            raise RuntimeError(f"Invalid instruction counts. See {log}")
        return dict(zip((key.decode() for key, _, _ in timings), counts, strict=True))
    return values


def median_interval(changes):
    """Central order statistics with at least 95% coverage for an independent sample."""
    ordered = sorted(changes)
    n = len(ordered)
    tail = 0
    for i in range(n // 2):
        tail += math.comb(n, i)
        if 40 * tail > 2 ** n:  # Each tail may contain at most 2.5% probability.
            return (ordered[i - 1], ordered[-i]) if i else None


def summarize(sides, key):
    series = [[run[key] for run in side] for side in sides]
    changes = [after / before - 1 for before, after in zip(*series, strict=True)]
    stats = []
    for values in series:
        stats.append(dict(median=statistics.median(values),
                          sd=statistics.stdev(values) if len(values) > 1 else None,
                          p10=sorted(values)[math.ceil(len(values) * .1) - 1],
                          p90=sorted(values)[math.ceil(len(values) * .9) - 1]))
    return dict(base=stats[0], current=stats[1], change=statistics.median(changes),
                interval=median_interval(changes) if key != "elf" else None)


def table(rows, title, sides, counting=False):
    rows.append(f'<h3>{title}</h3><section style="overflow:auto"><table style="width:100%;text-align:right">'
                '<thead><tr><th style="text-align:left">Workload</th><th>Base</th><th>Current</th>'
                '<th>Paired Δ</th><th>95% CI</th></tr></thead><tbody>')
    print(f"\n{title}\n{'Workload':<29} {'Base':>16} {'Current':>16} {'Paired Δ':>10}  95% CI")
    summary = {}
    for key, name in METRICS.items():
        if key not in sides[0][0]:
            continue
        result = summary[key] = summarize(sides, key)
        unit = "" if counting else (" B" if key == "elf" else " ms")
        fmt = ",.3f" if unit == " ms" else ",.0f"
        cells = []
        for side in ("base", "current"):
            stats = result[side]
            value = f"{stats['median']:{fmt}}{unit}"
            cells.append(value)
            if stats["sd"] is not None and key != "elf":
                cells[-1] += (f"<br><small>SD {stats['sd']:{fmt}}<br>"
                              f"P10–90 {stats['p10']:{fmt}}–{stats['p90']:{fmt}}</small>")
        change = result["change"]
        bounds = result["interval"]
        interval = "—"
        color = "#b4c4dc"
        if bounds:
            low, high = bounds
            interval = f"{low:+.2%} to {high:+.2%}"
            if low > 0 or high < 0:
                color = "#ffbd84" if change > 0 else "#67e8c6"
        left, right = (cell.split("<")[0] for cell in cells)
        print(f"{name:<29} {left:>16} {right:>16} {change:>+10.2%}  {interval}")
        rows.append(f'<tr style="vertical-align:top"><td style="text-align:left">{name}</td>'
                    f'<td>{cells[0]}</td><td>{cells[1]}</td><td style="color:{color}">{change:+.2%}</td>'
                    f'<td>{interval}</td></tr>')
    rows.append("</tbody></table></section>")
    return summary


def report(samples, labels, args, logs, counts):
    metadata = (f"{args.arch} · {args.framework} · Boots per build · timing {args.runs} · "
                f"counting {args.count_runs} · {logs.name} UTC")
    rows = ["<article><small>BRANCH COMPARISON</small>",
            f"<h2>{html.escape(labels[0])} → {html.escape(labels[1])}</h2><p>{metadata}</p>",
            "<p>Lower is better. Paired Δ is the median percentage change across boot pairs. "
            "Color highlights intervals that exclude zero.</p>"]
    print(f"\n{labels[0]} → {labels[1]}\n{metadata}")
    timings = table(rows, "Elapsed time and file size", samples)
    instructions = table(rows, "Guest instructions · separate boots", counts, True) if counts[0] else {}
    rows.append("<footer>Values show median, sample standard deviation and 10th–90th percentiles. "
                "The paired median interval requires at least six pairs. ELF size is fixed. "
                "Boot time includes firmware. Counts include interrupts during the workload. "
                "Packet processing compares native accessors with direct fields.</footer></article>")
    (logs / "samples.json").write_text(json.dumps(
        dict(builds=labels, configuration=metadata, measurements=samples, instruction_counts=counts,
             timing_summary=timings, instruction_summary=instructions), indent=2))
    with (ROOT / "benchmark-results.html").open("a", encoding="utf-8") as output:
        if not output.tell():
            output.write(Path(__file__).with_name("header.html").read_text())
        output.write("\n".join(rows) + "\n")
    print(f"Report: benchmark-results.html\nRaw samples: {logs / 'samples.json'}")


def paired_runs(folders, labels, arch, logs, runs, plugins=None):
    samples = [[], []]
    phase = "Counting" if plugins else "Timing"
    for index in range(runs):
        # Reverse the boot order after each pair to balance host drift.
        for side in ((0, 1) if index % 2 == 0 else (1, 0)):
            print(f"{phase} {index + 1}/{runs} · {labels[side]}", flush=True)
            tag = f"count-{index}" if plugins else index
            plugin = plugins[side] if plugins else None
            samples[side].append(measure(folders[side], arch, logs, tag, plugin))
    return samples


def compare(folders, labels, args, logs):
    plugins = None
    if args.count_runs:
        subprocess.run(["cc", "-O2", "-fPIC", "-shared", Path(__file__).with_name("instructions.c"),
                        "-o", logs / "instructions.so"], check=True)
        plugins = [counter_plugin(folder, logs) for folder in folders]
    samples = paired_runs(folders, labels, args.arch, logs, args.runs)
    counts = paired_runs(folders, labels, args.arch, logs, args.count_runs, plugins)
    report(samples, labels, args, logs, counts)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default="gen3")
    parser.add_argument("--arch", choices=["x64", "arm64"], default="x64")
    parser.add_argument("--framework", choices=["net10.0", "net11.0"], default="net11.0")
    parser.add_argument("--runs", type=int, default=12)
    parser.add_argument("--count-runs", type=int, default=3)
    args = parser.parse_args()
    if args.runs < 1:
        parser.error("--runs must be positive")
    if args.count_runs < 0:
        parser.error("--count-runs cannot be negative")
    base, head = revision(args.base), revision("HEAD")
    patch = subprocess.check_output(["git", "diff", "--binary", "HEAD", "--", "src", "tests",
                                     "Directory.Build.props", "Directory.Build.targets"], cwd=ROOT)
    suffix = "+" + hashlib.sha256(patch).hexdigest()[:10] if patch else ""
    branch = git("branch", "--show-current") or "HEAD"
    labels = [f"{args.base} {base[:10]}", f"{branch} {head[:10]}{suffix}"]
    stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d_%H-%M-%S")
    logs = ROOT / "artifacts/benchmark-compare" / stamp
    logs.mkdir(parents=True)
    print(" → ".join(labels), flush=True)
    with tempfile.TemporaryDirectory(prefix="cosmos-compare-") as temp:
        folders = [Path(temp) / name for name in ("base", "current")]
        with checkout(folders[0], base, b"", logs), checkout(folders[1], head, patch, logs):
            for folder in folders:
                build(folder, args.arch, args.framework, logs)
            compare(folders, labels, args, logs)


if __name__ == "__main__":
    main()
