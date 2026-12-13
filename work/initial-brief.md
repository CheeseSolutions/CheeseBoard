# Initial brief (from the user, 2026-12-13)

The user's original prompt for CheeseBoard, verbatim. The first sessions work from it (see "Initial task").
Lasting conclusions move to `docs/` (architecture, formats, milestones); this file is pruned once they exist.

---

Codename: CheeseBoard
# General
CheeseBoard is a hobbyist electronics schematic designer, a CAD for home electronics project. You can design schematics, lay out on perfboards, breadboards, veroboards and even PCBs. There is also a simulation mode for simulating the project. There is even a 3D view for the completed thing and the ability to export as a 3D model (useful for enclosure design in CheeseCAD).
# Features
* Support standard, existing open formats
* Extensible component library
    * Maybe even programmable for more complex ones for simulation
    * Idealized and real-world components
* Visually intuitive
    * Multiple footprints, like upright resistor on physical layout or band color coding
* Intuitive schematic editor with label support, auto-layout, ...
* Auto-layout and autoroute support for the layout phase
* Possibility for multiple layouts for the same schematic (like a perfboard, a breadboard, ...) to support the entire flow from prototyping to final product
* 3D view of the laid out thing
* Intuitive simulation, like the famous Falstad simulator
* Support for component "snippets"
    * Commonly used patterns
* Basic correctness analysis (no floating pins, ...)
# Initial task
* Research on how to make this reliable, extensible
* What formats to support to import/export
* Plan out architecture and milestones
* Ask me questions about things that were too vague
* Good sign for basic maturity: We can design a class-A amp or a vibrato pedal, simulate it, lay it out on a perfboard and export a 3D model file of it as well as a standard netlist.
