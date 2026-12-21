# Auto layout improvements (December 2026)

The plan: measure first, then let it run longer, then breadboards, then perfboards. Several boards (layouts linked by
connections, an assembly view as in CAD) is a design note for later, at the end of this file.

## The benchmark
`work/autolayout-bench.sh <out dir> [time] [seed]` lays out every sample on a breadboard and a perfboard with
`cheeseboard-cli layout`, and writes each result as a project, its build sheet as PNG, and `results.txt`. Judge by the
`quality` lines (`LayoutQuality`), not by the score: the score's weights are what changes.

## Baseline (main at 7f68e26, 24 cores)
| Board | Time | Wires | Length | Longest | Over parts | Crossings | Span |
|---|---|---|---|---|---|---|---|
| vibrato, breadboard 63 | 15 s | 39 | 313 | 22.0 | 17 | 14 | 58×13 |
| vibrato, breadboard 63 | 60 s | 37 | 262 | 16.8 | 15 | 19 | 61×13 |
| tremolo, breadboard 63 | 15 s | 32 | 219 | 23.8 | 11 | 19 | 55×13 |
| tremolo, breadboard 63 | 60 s | 30 | 201 | 14.0 | 10 | 7 | 55×13 |
| vibrato, perfboard 48×32 | 15 s | 0 | traces 266 | | | | 30×25 |
| vibrato, perfboard 48×32 | 60 s | 0 | traces 233 | | | | 31×23 |
| tremolo, perfboard 64×48 | 15 s | 0 | traces 189 | | | | 26×22 |
| tremolo, perfboard 64×48 | 60 s | 0 | traces 186 | | | | 24×23 |

The small samples are fine on both boards (at most 8 wires, one over a part). Four times the time helps little: the
breadboard model is what is wrong, not the search time.

What the breadboard pictures show, and why:
- Wires to the rails run diagonally across the board: the router joins the top and bottom rails of a net only through
  columns, so a lead in the lower half takes one long wire to the top rail rather than two short ones. A wire costs 10,
  a hole of length 0.3.
- Long wires along a row join columns of one net far apart: in the placement estimate a column of distance costs 0.4,
  an extra column 7.
- Parts spread over the whole board: breadboard compactness is a fifth of perfboard's.
