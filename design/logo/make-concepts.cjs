// Draws three logo concepts for Board Feed for NDI® and a preview sheet to choose from.
//   node make-concepts.cjs <out-folder>
// Needs sharp and opentype.js: `npm i sharp opentype.js`.
// Font: Barlow Semi Condensed (SIL OFL), from FONT_DIR or ./fonts; text is turned into outlines.
const fs = require("fs");
const path = require("path");
const sharp = require("sharp");
const opentype = require("opentype.js");
const fontDir = process.env.FONT_DIR || path.join(__dirname, "fonts");   // Barlow Semi Condensed (SIL OFL)
const bold = opentype.loadSync(path.join(fontDir, "BarlowSemiCondensed-Bold.ttf"));
const medium = opentype.loadSync(path.join(fontDir, "BarlowSemiCondensed-Medium.ttf"));

const NAVY = "#0F2B46", ORANGE = "#FF8A00", WHITE = "#FFFFFF", DARK = "#08182A", GRID = "#1E4468";

// --- the three icons, on a 512 × 512 canvas -------------------------------------------------------------
const tile = (inner) => `<rect x="16" y="16" width="480" height="480" rx="96" fill="${NAVY}"/>${inner}`;

function ledDots(x, y, w, h, step, r, color) {
  let s = "";
  for (let cy = y + step / 2; cy < y + h; cy += step)
    for (let cx = x + step / 2; cx < x + w; cx += step) s += `<circle cx="${cx}" cy="${cy}" r="${r}" fill="${color}"/>`;
  return s;
}

const icons = {
  // A: a screen sends its picture to the board
  "A-screen-to-board": tile(`
    <rect x="64" y="150" width="150" height="110" rx="12" fill="none" stroke="${WHITE}" stroke-width="18"/>
    <rect x="124" y="260" width="30" height="34" fill="${WHITE}"/><rect x="96" y="290" width="86" height="16" rx="8" fill="${WHITE}"/>
    <path d="M232 205 h52 v-30 l52 48 -52 48 v-30 h-52 z" fill="${ORANGE}"/>
    <rect x="300" y="128" width="0" height="0"/>
    <rect x="64" y="340" width="384" height="104" rx="14" fill="${DARK}" stroke="${WHITE}" stroke-width="12"/>
    ${ledDots(76, 352, 360, 80, 20, 5, ORANGE)}
    <rect x="352" y="150" width="96" height="110" rx="12" fill="none" stroke="${ORANGE}" stroke-width="0"/>`),
  // B: a video board sending, with signal waves
  "B-board-and-signal": tile(`
    <rect x="56" y="196" width="400" height="200" rx="20" fill="${DARK}" stroke="${WHITE}" stroke-width="16"/>
    ${ledDots(72, 212, 368, 168, 24, 6, GRID)}
    <path d="M206 246 L206 346 L296 296 Z" fill="${ORANGE}"/>
    <path d="M356 150 a60 60 0 0 1 60 60" fill="none" stroke="${ORANGE}" stroke-width="18" stroke-linecap="round"/>
    <path d="M356 102 a108 108 0 0 1 108 108" fill="none" stroke="${ORANGE}" stroke-width="18" stroke-linecap="round"/>
    <circle cx="356" cy="210" r="14" fill="${ORANGE}"/>`),
  // C: a picture fitted exactly into a board-shaped frame (the output size), with corner marks
  "C-fitted-frame": tile(`
    <rect x="56" y="156" width="400" height="200" rx="10" fill="${DARK}"/>
    <rect x="128" y="156" width="256" height="200" fill="${WHITE}"/>
    <path d="M128 356 L208 262 L262 318 L300 280 L384 356 Z" fill="${ORANGE}"/>
    <circle cx="320" cy="214" r="22" fill="${ORANGE}"/>
    <path d="M56 196 V156 H104 M408 156 H456 V196 M456 316 V356 H408 M104 356 H56 V316" fill="none" stroke="${ORANGE}" stroke-width="16" stroke-linecap="round" stroke-linejoin="round"/>`),
};

const svg = (inner, w = 512, h = 512) =>
  `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${inner}</svg>`;

// --- the wordmark: "Board Feed" and "for NDI®", as outlines ---------------------------------------------
function text(font, str, x, y, size, color) {
  return `<path d="${font.getPath(str, x, y, size).toPathData(2)}" fill="${color}"/>`;
}
function lockup(iconInner, dark) {
  const fg = dark ? WHITE : NAVY;
  const sub = dark ? "#C9D6E3" : "#4A6077";
  const icon = `<g transform="translate(0,0) scale(0.25)">${iconInner}</g>`;   // 128 px
  return icon + text(bold, "Board Feed", 148, 78, 64, fg) + text(medium, "for NDI®", 150, 116, 30, sub);
}

(async () => {
  const out = process.argv[2] || "concepts";
  fs.mkdirSync(out, { recursive: true });
  const rows = [];
  for (const [name, inner] of Object.entries(icons)) {
    fs.writeFileSync(path.join(out, `${name}.svg`), svg(inner));
    fs.writeFileSync(path.join(out, `${name}-lockup-light.svg`), svg(lockup(inner, false), 520, 128));
    fs.writeFileSync(path.join(out, `${name}-lockup-dark.svg`), svg(lockup(inner, true), 520, 128));
    rows.push(name);
  }
  // preview sheet: per concept, the icon at 256, 48, 32 and 16 px, and the lockup on light and dark
  const W = 1280, rowH = 300, H = rows.length * rowH + 40;
  const layers = [];
  let y = 20;
  for (const name of rows) {
    const inner = icons[name];
    const at = async (size) => sharp(Buffer.from(svg(inner))).resize(size, size).png().toBuffer();
    layers.push({ input: await at(256), left: 20, top: y });
    layers.push({ input: await at(48), left: 300, top: y + 20 });
    layers.push({ input: await at(32), left: 360, top: y + 28 });
    layers.push({ input: await at(16), left: 404, top: y + 36 });
    // the small sizes again, magnified ×4 without smoothing, to see what Windows really shows at 16 px
    layers.push({ input: await sharp(await at(16)).resize(64, 64, { kernel: "nearest" }).png().toBuffer(), left: 300, top: y + 90 });
    const light = await sharp(Buffer.from(svg(lockup(inner, false), 520, 128))).png().toBuffer();
    const dark = await sharp(Buffer.from(svg(`<rect width="520" height="128" fill="${DARK}"/>` + lockup(inner, true), 520, 128))).png().toBuffer();
    layers.push({ input: light, left: 460, top: y });
    layers.push({ input: dark, left: 460, top: y + 140 });
    const label = await sharp(Buffer.from(svg(text(bold, name.slice(0, 1), 0, 60, 72, NAVY), 60, 80))).png().toBuffer();
    layers.push({ input: label, left: 1000, top: y + 20 });
    y += rowH;
  }
  await sharp({ create: { width: W, height: H, channels: 4, background: "#F2F4F7" } }).composite(layers).png().toFile(path.join(out, "preview.png"));
  console.log("wrote", out);
})();
