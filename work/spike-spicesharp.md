# Spike: SpiceSharp as the live simulation engine (2026-12-13)

Question (M0): can SpiceSharp run an endless, Falstad-style transient that the UI reads 60 times a second while pots
and switches change? Answer: **yes**. Measured on a Ryzen 9 5900X, Release, JIT, .NET 11.0.100, SpiceSharp 3.2.3,
SpiceSharpBehavioral 3.2.0. The spike code was throwaway; the findings that matter are here.

## Findings
- **Endless and chunked:** `new Transient("tran", new Trapezoidal { StopTime = 1e9, MaxStep = …, InitialStep = … })`.
  Pull `tran.Run(ckt, Transient.ExportTransient)`'s enumerator until `tran.Time` reaches the target; stop pulling to
  pause; `Dispose()` ends the run. Memory stays flat (about 1.5 KB of allocation per accepted point, gen0 only).
  - Set `MaxStep` explicitly; the default is (stop − start)/50.
  - Don't use `FixedTrapezoidal`: it throws `TimestepTooSmallException` on the first Newton failure (clipping amp,
    3-stage amp).
- **Parameter changes while running:** set the entity parameter, then call
  `tran.EntityBehaviors[name].GetValue<ITemperatureBehavior>().Temperature()` (resistors precompute their
  conductance). Source values (`DcValue`) apply at once. A `VoltageSwitch` on a control source flips cleanly. 600
  pot changes in 600 frames: correct.
- **Speed** (simulated seconds per wall second):

  | Circuit | max step 5 µs | 10 µs | 20 µs |
  |---|---|---|---|
  | 1 BJT stage, 100 mV in (clipping) | 1.6–1.8× | 3.3× | 6.5× |
  | 1 BJT stage, 1 mV in | 2.1× | 4.2× | 7.7× |
  | 3 BJT stages | 0.71× | 1.28× | 2.1× |

  First run: about 50 ms of setup and JIT (100 ms with a behavioural source).
- **Koren 12AX7 as a behavioural source:** converges (operating point matches a C# reference: 0.806 mA; a
  common-cathode stage gives 58.5× gain), 1.1–1.3× real time at 5 µs. **Bug in SpiceSharpBehavioral 3.2.0:** the
  derivative of a division whose divisor depends on a node voltage is wrong (−1/b² instead of −a/b²). Workaround:
  write `a*(1/b)`. To report upstream.
- **Reading results:** cheapest is to map nodes once
  (`state.Map[state.GetSharedVariable("n")]` on `IBiasingSimulationState`) and read `state.Solution[i]`: 1.8 ns per
  value. Exports cost about 15 ns and read 0 after the run ends.

## Decisions for M2
- A simulation thread owns the engine; it pulls the enumerator to the wall-clock target each tick (capped, so it falls
  behind gracefully), applies queued parameter changes between pulls (set and `Temperature()`), and copies the
  solution into a double buffer the UI reads.
- Default max step 10–20 µs (still full 1 kHz detail); 5 µs for small circuits. Show the real-time factor and slow
  simulated time when it drops below 1×.
- Tubes: a custom C# SpiceSharp component with exact derivatives (faster), or generated behavioural expressions
  with the division workaround.
- Fallback if larger pedals don't keep up: a Falstad-style fixed-step companion-model solver of our own. Nothing
  forces it yet.
