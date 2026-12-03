# Board Feed logo

A monitor whose picture goes up (orange arrow) into a wide LED board with "exact fit" corner marks.
Navy `#122A47`, orange `#FF8A00`.

- `files/`: the finished logo: icon SVG and PNGs (16–512 px; up to 32 px use a simpler drawing), horizontal and
  stacked lockups for light and dark backgrounds, `BoardFeed.ico`, and `preview.png`.
- `make-logo.cjs` rebuilds `files/`: `npm i sharp opentype.js`, then `node make-logo.cjs files`.
  It uses **Inter** Bold and Regular (set `INTER_DIR` to the folder with `Inter-Bold-slnt=0.ttf` and
  `Inter-Regular-slnt=0.ttf`). The text is turned into outlines, so the SVGs need no fonts.
- `make-concepts.cjs` and `concepts/` are earlier ideas. They use **Barlow Semi Condensed** (set `FONT_DIR`).
- After rebuilding, copy `files/BoardFeed.ico` to `src/BoardFeed/BoardFeed.ico`.

## Font credits

- Inter, by Rasmus Andersson: SIL Open Font License 1.1 (https://rsms.me/inter/).
- Barlow, by Jeremy Tribby: SIL Open Font License 1.1 (https://github.com/jpt/barlow).
