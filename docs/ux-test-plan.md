# Playtest round 6

Three small levels with the points round 5 left open, on one page to click through:
[ux-answers/index.html](ux-answers/index.html). As an artifact it saves the answers itself; opened as a file, "Copy my answers" gives the text.

```bash
./play.sh test
```

It opens `~/ux-test-6`; older rounds: `./play.sh test5`, `test4`, `test3`, `test2`, `test1`. Levels 1 and 2 need only the editor. 3 is for F5, which
overwrites only the editor's own test map in DrainSim. The levels are made by `../DrainSimMapEditor-dev/ux-test-levels/make6.py OUTDIR`.

| Level | Tests |
|---|---|
| 1 Middle of a wall | a carried or placed block takes the middle of a wall: along it, at its middle dot, on its top |
| 2 Pool and gauge | the tab lies over the ruler from every side, one label while dragging |
| Brookvale Park, imported again | heaps of about 2 m on the park's ground, no orange lines at pak models |
| 3 How small can a window be | in the game: 1.05 m wide and 1.65 / 1.50 / 1.35 m high, 1.85 m high and 0.90 / 0.75 / 0.60 m wide |
