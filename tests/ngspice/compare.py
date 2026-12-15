#!/usr/bin/env python3
"""Compares CheeseBoard's simulation with ngspice on the samples; run by hand, as ngspice is not on the CI machines.

    dotnet build && python3 tests/ngspice/compare.py [path to ngspice]

Time runs: the stored references (tests/CheeseBoard.Simulation.Tests/References) against ngspice's .tran, as a share of
each signal's range. Small signals: `cheeseboard-cli response` against .ac. Exits with 1 if they are further apart than
expected.
"""
import bisect, cmath, math, pathlib, re, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
NGSPICE = sys.argv[1] if len(sys.argv) > 1 else "ngspice"
TIME_RUNS = {  # nets, power-on, end
    "class-a-transistor": (["OUT", "Net-(C1-2)", "Net-(C2-1)"], False, 5e-3),
    "class-a-tube": (["OUT", "Net-(C2-1)", "Net-(C3-1)"], False, 5e-3),
    "vibrato": (["SWEEP", "LFO", "OUT", "DRAIN1"], True, 0.75),
}
RESPONSES = ["class-a-transistor", "class-a-tube", "vibrato", "tremolo"]


def cli(*args):
    command = ["dotnet", "run", "--no-build", "--project", str(ROOT / "src/CheeseBoard.Cli"), "--", *args]
    return subprocess.run(command, capture_output=True, text=True, check=True).stdout


def ngspice(netlist, analysis, vectors):
    """Runs a netlist with another analysis; the rows of the vectors, the time or frequency first."""
    with tempfile.TemporaryDirectory() as folder:
        out = pathlib.Path(folder) / "out.txt"
        control = f".control\nrun\nset wr_singlescale\nwrdata {out} {vectors}\n.endc\n.end\n"
        circuit = pathlib.Path(folder) / "circuit.cir"
        circuit.write_text(re.sub(r"(?m)^\.op$", analysis, netlist).replace(".end\n", control))
        result = subprocess.run([NGSPICE, "-b", str(circuit)], capture_output=True, text=True)
        if not out.exists():
            sys.exit(f"ngspice failed:\n{result.stdout}{result.stderr}")
        return [[float(x) for x in line.split()] for line in out.read_text().splitlines() if line.strip()]


def node(net):
    return re.sub(r"[^A-Za-z0-9]+", "_", net).strip("_").lower()


bad = False
for name, (nets, power_on, end) in TIME_RUNS.items():
    netlist = cli("netlist", str(ROOT / f"samples/{name}.cheeseboard"))
    if power_on:  # The supplies come up over 1 ms, as in the app.
        netlist = re.sub(r"(?m)^(V_\S+ \S+ 0) DC (\S+)$", r"\1 DC \2 PULSE(0 \2 0 1m 1m 1e10 2e10)", netlist)
    rows = ngspice(netlist, f".tran 10u {end} 0 10u" + (" uic" if power_on else ""), " ".join(f"v({node(n)})" for n in nets))
    times = [r[0] for r in rows]
    lines = (ROOT / f"tests/CheeseBoard.Simulation.Tests/References/{name}.csv").read_text().splitlines()[1:]
    reference = [[float(x) for x in line.split(",")] for line in lines]
    for k, net in enumerate(nets, 1):
        worst = 0
        for r in reference:
            i = min(max(bisect.bisect_left(times, r[0]), 1), len(times) - 1)
            along = (r[0] - times[i - 1]) / (times[i] - times[i - 1])
            worst = max(worst, abs(rows[i - 1][k] + along * (rows[i][k] - rows[i - 1][k]) - r[k]))
        span = max(r[k] for r in reference) - min(r[k] for r in reference)
        ok = worst <= max(0.02 * span, 1e-3)
        bad |= not ok
        print(f"{'ok ' if ok else 'BAD'} {name} {net}: off by {worst:.3g} V of {span:.3g} V ({100 * worst / span:.2f} %)")

for name in RESPONSES:
    sample = str(ROOT / f"samples/{name}.cheeseboard")
    netlist = re.sub(r"(?m)^(V1 \S+ \S+ DC \S+) SIN", r"\1 AC 1 SIN", cli("netlist", sample))
    theirs = ngspice(netlist, ".ac dec 30 10 1meg", "v(out)")
    ours = [[float(x) for x in line.split(",")] for line in cli("response", sample, "--probe", "OUT", "--to", "1meg").splitlines()[1:]]
    decibels = degrees = 0
    for (f, gain, phase), (g, re_, im) in zip(ours, theirs, strict=True):
        assert abs(f / g - 1) < 1e-3
        z = complex(re_, im)
        decibels = max(decibels, abs(20 * math.log10(abs(z)) - gain))
        degrees = max(degrees, abs((math.degrees(cmath.phase(z)) - phase + 180) % 360 - 180))
    ok = decibels < 0.01 and degrees < 0.1
    bad |= not ok
    print(f"{'ok ' if ok else 'BAD'} {name} response: off by {decibels:.4f} dB, {degrees:.3f} degrees")
sys.exit(1 if bad else 0)
