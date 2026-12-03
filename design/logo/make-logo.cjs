// Board Feed for NDI® logo: flat vector rebuild of the owner's chosen design (made with Gemini, 2026-12-01):
// a monitor whose picture goes up (orange arrow) into a wide LED board with "exact fit" corner marks.
//   node make-logo.cjs <out-folder>
// Writes SVGs (icon, small icon, horizontal and stacked lockups, light and dark), PNGs, BoardFeed.ico and preview.png.
// Needs sharp and opentype.js: `npm i sharp opentype.js`.
// Font: Inter (SIL Open Font License), Bold and Regular; text is turned into outlines, so the SVGs need no fonts.
const fs = require("fs");
const path = require("path");
const sharp = require("sharp");
const opentype = require("opentype.js");
const fontDir = process.env.INTER_DIR || path.join(process.env.LOCALAPPDATA || "", "Microsoft/Windows/Fonts");
const bold = opentype.loadSync(path.join(fontDir, "Inter-Bold-slnt=0.ttf"));
const regular = opentype.loadSync(path.join(fontDir, "Inter-Regular-slnt=0.ttf"));

const C = {
  navy: "#122A47", boardBg: "#1E3F66", orange: "#FF8A00", orangeDark: "#D96B00", orangeLight: "#FFAE3D",
  white: "#FFFFFF", sub: "#4A6585", subDark: "#C5D3E3", darkBg: "#0D1E33", tileEdgeDark: "#2E5A8A",
};

// --- the icon on a 512 × 512 canvas (measured from the chosen design) ------------------------------------------
function icon({ dark = false } = {}) {
  const edge = dark ? `<rect x="2" y="2" width="508" height="508" rx="100" fill="none" stroke="${C.tileEdgeDark}" stroke-width="6"/>` : "";
  const bracket = (x, y, dx, dy) =>
    `<path d="M${x} ${y + dy * 23} V${y} H${x + dx * 23}" fill="none" stroke="${C.white}" stroke-width="7"/>`;
  return `
  <rect x="0" y="0" width="512" height="512" rx="100" fill="${C.navy}"/>${edge}
  <rect x="107" y="68" width="342" height="164" rx="22" fill="${C.boardBg}" stroke="${C.white}" stroke-width="13"/>
  <rect x="128" y="89" width="300" height="122" rx="7" fill="${C.orangeDark}"/>
  <rect x="145" y="103" width="266" height="94" rx="6" fill="${C.orange}"/>
  ${bracket(157, 113, 1, 1)}${bracket(399, 113, -1, 1)}${bracket(157, 187, 1, -1)}${bracket(399, 187, -1, -1)}
  <rect x="64" y="278" width="196" height="138" rx="15" fill="${C.white}"/>
  <rect x="81" y="296" width="163" height="99" rx="6" fill="${C.orange}"/>
  <rect x="97" y="312" width="95" height="61" rx="4" fill="${C.orangeLight}"/>
  <rect x="142" y="414" width="34" height="24" fill="${C.white}"/>
  <rect x="107" y="436" width="104" height="18" rx="9" fill="${C.white}"/>
  <path d="M282 372 C342 372 379 352 379 300" fill="none" stroke="${C.orange}" stroke-width="34" stroke-linecap="round"/>
  <path d="M381 241 L428 297 L334 297 Z" fill="${C.orange}"/>`;
}

// the same idea with fewer, bolder shapes for 16–32 px: no corner marks, no inner bands, a thicker arrow
function iconSmall() {
  return `
  <rect x="0" y="0" width="512" height="512" rx="96" fill="${C.navy}"/>
  <rect x="96" y="56" width="368" height="184" rx="20" fill="${C.orange}" stroke="${C.white}" stroke-width="30"/>
  <rect x="40" y="276" width="236" height="168" rx="16" fill="${C.white}"/>
  <rect x="66" y="302" width="184" height="116" rx="4" fill="${C.orange}"/>
  <rect x="124" y="440" width="68" height="30" fill="${C.white}"/>
  <path d="M300 380 C372 380 400 350 400 316" fill="none" stroke="${C.orange}" stroke-width="56" stroke-linecap="round"/>
  <path d="M400 252 L466 330 L334 330 Z" fill="${C.orange}"/>`;
}

const svg = (inner, w, h) => `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${inner}</svg>`;
const words = (font, str, x, y, size, color) => {
  const p = font.getPath(str, x, y, size);
  return { d: `<path d="${p.toPathData(2)}" fill="${color}"/>`, w: font.getAdvanceWidth(str, size) };
};

// "Board" navy (white on dark), "Feed" orange, "for NDI®" smaller underneath
function wordmark(x, y, size, dark, align = "left") {
  const space = bold.getAdvanceWidth(" ", size);
  const wBoard = bold.getAdvanceWidth("Board", size), wFeed = bold.getAdvanceWidth("Feed", size);
  const total = wBoard + space + wFeed;
  const subSize = size * 0.42;
  const wSub = regular.getAdvanceWidth("for NDI®", subSize);
  const x0 = align === "center" ? x - total / 2 : x;
  const xs = align === "center" ? x - wSub / 2 : x + size * 0.04;
  return words(bold, "Board", x0, y, size, dark ? C.white : C.navy).d +
         words(bold, "Feed", x0 + wBoard + space, y, size, C.orange).d +
         words(regular, "for NDI®", xs, y + size * 0.62, subSize, dark ? C.subDark : C.sub).d;
}

const horizontal = (dark) => {
  const bg = dark ? `<rect width="1400" height="320" fill="${C.darkBg}"/>` : "";
  return svg(`${bg}<g transform="translate(24,24) scale(0.53125)">${icon({ dark })}</g>${wordmark(340, 190, 150, dark)}`, 1400, 320);
};
const stacked = (dark) => {
  const bg = dark ? `<rect width="1000" height="1080" fill="${C.darkBg}"/>` : "";
  return svg(`${bg}<g transform="translate(244,40)">${icon({ dark })}</g>${wordmark(500, 760, 150, dark, "center")}`, 1000, 1080);
};

// ICO with PNG images inside (Windows Vista and later)
function ico(pngs) {
  const header = Buffer.alloc(6 + 16 * pngs.length);
  header.writeUInt16LE(0, 0); header.writeUInt16LE(1, 2); header.writeUInt16LE(pngs.length, 4);
  let offset = header.length;
  pngs.forEach(({ size, data }, i) => {
    const e = 6 + 16 * i;
    header.writeUInt8(size >= 256 ? 0 : size, e); header.writeUInt8(size >= 256 ? 0 : size, e + 1);
    header.writeUInt8(0, e + 2); header.writeUInt8(0, e + 3);
    header.writeUInt16LE(1, e + 4); header.writeUInt16LE(32, e + 6);
    header.writeUInt32LE(data.length, e + 8); header.writeUInt32LE(offset, e + 12);
    offset += data.length;
  });
  return Buffer.concat([header, ...pngs.map(p => p.data)]);
}

(async () => {
  const out = process.argv[2] || "files";
  fs.mkdirSync(out, { recursive: true });
  const write = (name, text) => fs.writeFileSync(path.join(out, name), text);
  const png = (text, w) => sharp(Buffer.from(text)).resize(w).png().toBuffer();

  const iconSvg = svg(icon(), 512, 512), smallSvg = svg(iconSmall(), 512, 512);
  write("board-feed-icon.svg", iconSvg);
  write("board-feed-icon-small.svg", smallSvg);
  write("board-feed-horizontal.svg", horizontal(false));
  write("board-feed-horizontal-dark.svg", horizontal(true));
  write("board-feed-stacked.svg", stacked(false));
  write("board-feed-stacked-dark.svg", stacked(true));
  for (const [name, w] of [["board-feed-horizontal", 1400], ["board-feed-horizontal-dark", 1400], ["board-feed-stacked", 1000], ["board-feed-stacked-dark", 1000]])
    fs.writeFileSync(path.join(out, `${name}.png`), await png(fs.readFileSync(path.join(out, `${name}.svg`)), w));

  // icon PNGs: the small drawing up to 32 px, the full one from 40 px
  const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256, 512];
  const pngs = [];
  for (const s of sizes) {
    const data = await png(s <= 32 ? smallSvg : iconSvg, s);
    fs.writeFileSync(path.join(out, `board-feed-icon-${s}.png`), data);
    if (s <= 256) pngs.push({ size: s, data });
  }
  fs.writeFileSync(path.join(out, "BoardFeed.ico"), ico(pngs));

  // preview: real sizes on light and dark, the 16 and 32 px magnified without smoothing, and the lockups
  const layers = [];
  const bgs = [["#F2F4F7", 0], ["#1F1F1F", 140]];
  for (const [bg, top] of bgs) {
    layers.push({ input: { create: { width: 1400, height: 140, channels: 4, background: bg } }, left: 0, top });
    let x = 20;
    for (const s of [128, 64, 48, 32, 24, 16]) {
      layers.push({ input: await png(s <= 32 ? smallSvg : iconSvg, s), left: x, top: top + 6 }); x += s + 24;
    }
    for (const s of [32, 16]) {
      const zoom = await sharp(await png(smallSvg, s)).resize(s * 4, s * 4, { kernel: "nearest" }).png().toBuffer();
      layers.push({ input: zoom, left: x, top: top + 6 }); x += s * 4 + 24;
    }
  }
  layers.push({ input: await png(horizontal(false), 700), left: 0, top: 290 });
  layers.push({ input: await png(horizontal(true), 700), left: 700, top: 290 });
  layers.push({ input: await png(stacked(false), 330), left: 180, top: 460 });
  layers.push({ input: await png(stacked(true), 330), left: 880, top: 460 });
  await sharp({ create: { width: 1400, height: 830, channels: 4, background: "#FFFFFF" } }).composite(layers).png().toFile(path.join(out, "preview.png"));
  console.log("wrote", out);
})();
