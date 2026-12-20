# Several boards: a design note

Not built yet. The user's direction (2026-12-20): a circuit spread over several boards is several layouts linked by
connections, seen together in an assembly view as in CAD. Hybrids (a perfboard module plugged into a breadboard) belong
to that view. This note is the design to start from; settle the open questions at the end before building.

## Why
- Boards are sold in fixed sizes: a circuit that does not fit one goes on two, joined by wires or headers.
- A big breadboard build is often two or three breadboards side by side, their rails joined.
- A finished piece of a circuit (a power supply, an LFO) is built on perfboard and plugged into a breadboard to try the
  rest.
- An enclosure needs every board in place: positions, stacking, the cables between them.

## 1. Board catalogue (small, can come first)
- `BoardCatalogue` (Core): the sizes as sold, by kind, with their names. Check them against sellers before use:
  perfboard 40×60, 50×70, 60×80, 70×90, 80×120 and 90×150 mm; stripboard 64×95 and 100×160 mm; breadboard mini
  (170 holes), half (400) and full (830).
- "New board" offers them; the size boxes stay for any other size. A layout remembers which catalogue size it is (or
  none), so Crop and the size boxes make it a custom size again.
- Auto layout can try the catalogue's sizes from small to big and keep the smallest that routes ("Smallest board").

## 2. Assemblies and links
- An `Assembly` in the project: a name, its layouts (each with a pose in 3D: position, rotation, height above the one
  below) and its `Link`s. Every layout that exists today becomes an assembly of one. The file format needs a new version
  and a migration; nothing changes for projects with one board.
- Within an assembly, each component is placed on at most one of its layouts. A layout's tray shows the parts placed on
  none of them, and "Move to Board 2" sends a part across.
- A `Link` joins nets between two layouts. On each side is a connector, placed like a part: a pin header, solder pads at
  the edge, or a cable's end (the off-board `wires-n` footprint already behaves like that). It has one pin per net it
  carries, and a kind for what is between the two sides: loose wires, a ribbon, a header in a socket, or module pins in a
  breadboard. `BoardAnalysis` treats a connector pin as a lead of its net, so routing and DRC need nothing new.
- An assembly check: a net with leads on two layouts and no link to carry it is an error; a link pin on a net the other
  side does not have is a warning; ground and the supply are expected on every board that uses them.
- Exports: the BOM counts the connectors and cables; the build sheet has a page per board and a table of the links.

## 3. Splitting a circuit
- "Split onto boards": the user picks the kind and size (from the catalogue), and either the number of boards or "as
  few as fit". The schematic is cut so that as few nets as possible cross: components and nets as a hypergraph,
  Fiduccia–Mattheyses min-cut, each part weighted by its area, each board's capacity its usable area. Ground and the
  supply do not count as cut, since every board gets them anyway.
- Each crossing net gets a link pin. Links go to the edge that faces the other board (auto layout's edge cost already
  does this for off-board parts); then auto layout runs on each board.
- Several breadboards: each breadboard is one board of the assembly; their rails are joined by a link like any net.

## 4. Assembly view (later)
- A tab for each assembly: the boards in 3D with their poses (side by side, stacked on standoffs, one plugged into
  another), with the links drawn as wires, ribbons or headers between their pins. Moving a board changes its pose.
- Exports of the whole assembly: glTF, STL, 3MF and STEP, for the enclosure in CheeseCAD.
- Hybrids: a layout used as a part of another. Its connector pins pointing down are the part's footprint (a module
  pinout), so a perfboard module goes into a breadboard like an IC, and its circuit stays on its own board.

## Order
The catalogue first, then assemblies and links with their check, then splitting, then the assembly view and modules.
The first two are useful on their own: two boards wired by hand, and checked.

## Open questions
- Does a link belong in the schematic too (a connector symbol on each side, as in KiCad), or only in the layouts? Only
  the layouts keeps the schematic clean; in the schematic, connectors would also show in simulations and netlists.
- One project with several assemblies (a breadboard version and a perfboard version), or one assembly per project?
- Can one layout belong to two assemblies (the same module in two builds)?
