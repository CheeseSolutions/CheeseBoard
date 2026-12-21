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

## Breadboard step (branch `breadboard-layout`)
Four seeds each (1–4), 15 s, 24 cores, 63-column board; "figure" is unrouted×250 + wires×12 + length + over×10 +
crossings×3 + traces, to compare runs (lower is better).

| Board | Version | Wires | Length | Over parts | Crossings | Figure (min–max) |
|---|---|---|---|---|---|---|
| vibrato, breadboard | main | 41.2 | 331 | 13.8 | 21.5 | 1028 (981–1057) |
| vibrato, breadboard | branch | 32.5 | 184 | 5.8 | 0.5 | 634 (589–673) |
| tremolo, breadboard | main | 31.0 | 224 | 8.8 | 10.0 | 714 (697–745) |
| tremolo, breadboard | branch | 25.5 | 137 | 2.5 | 1.8 | 473 (459–491) |
| vibrato, perfboard 48×32 | main | | traces 258 | | | 262 (242–296) |
| vibrato, perfboard 48×32 | branch | | traces 220 | | | 220 (213–228) |
| tremolo, perfboard 64×48 | main | | traces 182 | | | 182 (160–218) |
| tremolo, perfboard 64×48 | branch | | traces 172 | | | 172 (160–188) |

What made the difference, in order of effect:
1. Rail bridges, and wires priced by length (squared), diagonals and bodies under them: rail wires go straight.
2. The estimate as a tree over half columns priced like the router, and crossings and long wires in the score.
3. Moves that put a lead where another lead of its net is (all boards), and leads of ground and the supply straight
   into their rails. 3500 annealing moves per part between routings on a breadboard (was 1000): the estimate is now
   good enough that annealing longer pays.

Tried and dropped: workers refining layouts of their own and taking the overall best only now and then (no
difference over four seeds). Regenerating the samples: their short search (one worker, 24 rounds) came out mixed.

Still open: a few long wires along a row (16–20 holes) where a net's columns are far apart; more time helps a little
(vibrato 32 → 30 wires at 60 s).

## Perfboard step (branch `perfboard-layout`)
Tight boards are where perfboards differ: 24×18 holes, four seeds each, 15 s.

| Board | Version | Jumpers | Jumper length | Over parts | Traces | Figure (min–max) |
|---|---|---|---|---|---|---|
| vibrato | main | 11.8 | 76 | 3.5 | 268 | 523 (426–583) |
| vibrato | breadboard step | 5.8 | 36 | 2.0 | 255 | 381 (320–460) |
| vibrato | + centre moves | 5.5 | 29 | 0.2 | 246 | 344 (291–388) |
| tremolo | main | 4.0 | 20 | 0 | 232 | 300 (272–334) |
| tremolo | breadboard step | 1.2 | 6 | 0 | 200 | 221 (164–304) |
| tremolo | + centre moves | 1.2 | 6 | 0 | 192 | 214 (168–321) |

The join moves of the breadboard step did most of it; moves of a part to the middle of the leads it connects to
(a tenth of the moves) add a little, and change nothing measurable on breadboards. Both samples now route without
jumpers on 28×20 (vibrato: 3 jumpers) and 30×24, the size of a 70×90 mm board; the old note said the vibrato needed
48×32. Not done: a congestion map in the estimate; with so few jumpers left it is not worth its cost yet.
