#!/usr/bin/env node
// Draws the remote FAQ images of the generation-B clients from each manifest here (txmd5.json: Tai Xiu MD5, docs/cong/go88/
// HOP-DONG-TAI-XIU-MD5.md §11 item 3; taixiu.json: Tai Xiu 100, HOP-DONG-TAI-XIU.md §6) and template.html, in the bundled fonts alone
// (fonts/, SIL OFL 1.1), and writes them with one lock per manifest where the api embeds them:
//   backend/src/Platform.Api/Dialects/SimmsJson/Faq/<name>.png and <manifest>.lock.json (the sha256 of every source and every image).
// Platform.GameHost.Tests pins Tai Xiu MD5's numbers to the code (TaiXiuMd5RulesImageTests), Tai Xiu 100's text to the operator's own
// popup (TaiXiuRulesImageTests) and every lock to the files (FaqImagesTests): a number or a line changed without running this again fails them.
// Chromium is the e2e harness's Playwright (e2e/package.json): no package of its own. The browser is the machine's Chrome, as the e2e
// flows run it (FAQ_CHROME, else E2E_CHROME, else Chrome's usual path on Windows). Each image is drawn twice and must come out the same,
// byte for byte; a line that leaves its zone, text under the drawn button, a zone below the part a popup shows, or a glyph from any font
// but the bundled ones stops the run with nothing written — for any image of any manifest.
//   node tools/faq-images/render.mjs                   (FAQ_PREVIEW_DIR=<dir>: every draw there too, kept or not)
import crypto from 'node:crypto';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '..', '..');
const out = path.join(repo, 'backend', 'src', 'Platform.Api', 'Dialects', 'SimmsJson', 'Faq');
const { chromium } = createRequire(path.join(repo, 'e2e', 'package.json'))('playwright');

// What every image is drawn from, its manifest besides.
const SHARED = [
  'template.html', 'render.mjs', 'fonts/SourceSans3-Regular.ttf', 'fonts/SourceSans3-Semibold.ttf', 'fonts/SourceSans3-Bold.ttf', 'fonts/OFL.txt',
  'dice/dice-1.png', 'dice/dice-6.png',
];
// Source Sans 3: the open font nearest the Myriad the client's own popups are set in; its Semibold file names a family of its own.
const FONT_FAMILIES = ['Source Sans 3', 'Source Sans 3 Semibold'];
const sha256 = (bytes) => crypto.createHash('sha256').update(bytes).digest('hex');
const relative = (file) => path.relative(repo, file).split(path.sep).join('/');

// Every manifest: each *.json here.
const manifests = fs.readdirSync(here).filter((f) => f.endsWith('.json')).sort()
  .map((file) => ({ file, base: file.slice(0, -'.json'.length), ...JSON.parse(fs.readFileSync(path.join(here, file), 'utf8')) }));
const template = fs.readFileSync(path.join(here, 'template.html'), 'utf8');
const fontUrl = (file) => `data:font/ttf;base64,${fs.readFileSync(path.join(here, 'fonts', file)).toString('base64')}`;
// The client's own dice (Spines/DiceRoll, frames 26 and 31, cropped to what is drawn): the faces a line may show.
const diceUrl = Object.fromEntries([1, 6].map((face) => [face, `data:image/png;base64,${fs.readFileSync(path.join(here, 'dice', `dice-${face}.png`)).toString('base64')}`]));

// "1.000.000.000": the client's own grouping (vi-VN), done here rather than by Intl, whose output follows the machine's ICU.
const grouped = (value) => String(value).replace(/\B(?=(\d{3})+(?!\d))/g, '.');
// "1,98": basis points as a ratio, a comma for the decimal point, no trailing zero. "2": basis points as a percentage, the same way.
const ratio = (basisPoints) => String(basisPoints / 10_000).replace('.', ',');
const percent = (basisPoints) => String(basisPoints / 100).replace('.', ',');
function fill(manifest, text) {
  const filled = text.replace(/\$\{([A-Za-z][A-Za-z0-9]*)(?:\|(ratio|percent))?\}/g, (_, name, format) => {
    const number = manifest.numbers[name];
    if (number) {
      if (format === 'ratio') return ratio(number.value);
      if (format === 'percent') return percent(number.value);
      return number.value >= 1_000 ? grouped(number.value) : String(number.value);
    }
    if (!format && manifest.example && Object.hasOwn(manifest.example, name)) return String(manifest.example[name]);
    throw new Error(`no number or example field "${name}"${format ? ` with |${format}` : ''}`);
  });
  if (filled.includes('${')) throw new Error(`a mark left unfilled: ${filled}`);
  return filled;
}
const escape = (text) => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
// **a key word** (gold), __a name__ (white, bold), after escaping, and a new line: the marks a line may carry.
const markup = (manifest, text) => escape(fill(manifest, text))
  .replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/__(.+?)__/g, '<strong>$1</strong>').replace(/\n/g, '<br>');

// A card of a "cards" line: its coins ("DDDT": D red, T white), then its lines, each after " | ".
function drawCard(manifest, text) {
  const [coins, ...lines] = text.split(' | ');
  if (!/^[DT]+$/.test(coins) || lines.length === 0) throw new Error(`no card in "${text}"`);
  const row = [...coins].map((coin) => `<i class="${coin === 'D' ? 'red' : 'white'}"></i>`).join('');
  return `<div class="card"><div class="coins">${row}</div>${lines.map((line) => `<div>${markup(manifest, line)}</div>`).join('')}</div>`;
}

// A line by its kind: "lead" (orange, no dot), "centre" (no dot), "fraction" (what is over the bar, a new line, what is under it), "cards"
// (a row of cards, one a line), or a dotted line — with three dice of one face before its text when it names one ("dice").
function drawLine(manifest, line) {
  if (line.kind === 'fraction') {
    const [over, under] = line.text.split('\n').map((part) => markup(manifest, part));
    return `<div class="line fraction"><span>${over}</span><span>${under}</span></div>`;
  }
  if (line.kind === 'cards') return `<div class="line cards">${line.text.split('\n').map((card) => drawCard(manifest, card)).join('')}</div>`;
  if (line.kind && !['lead', 'centre'].includes(line.kind)) throw new Error(`no line of kind "${line.kind}"`);
  if (line.dice && !diceUrl[line.dice]) throw new Error(`no dice of face ${line.dice}`);
  const dice = line.dice ? `<span class="dice">${`<img src="${diceUrl[line.dice]}" alt="">`.repeat(3)}</span>` : '';
  return `<div class="line ${line.kind ?? 'dot'}${dice ? ' rolled' : ''}">${dice}<span>${markup(manifest, line.text)}</span></div>`;
}

function body(manifest, image) {
  const zones = image.zones.map((zone) => {
    const sections = zone.sections.map((id) => {
      const section = manifest.sections[id];
      if (!section) throw new Error(`${image.name}: no section "${id}"`);
      const lines = section.lines.map((line) => drawLine(manifest, line)).join('');
      const label = section.label ? `<div class="label">${escape(section.label)}</div>` : '';
      return `<div class="section ${id}">${label}${lines}</div>`;
    }).join('');
    return `<div class="zone" style="left:${zone.x}px;top:${zone.y}px;width:${zone.width}px;height:${zone.height}px">${sections}</div>`;
  }).join('\n');
  const guide = image.guideAt
    ? `\n<div class="guide" style="left:${image.guideAt.x}px;top:${image.guideAt.y}px;width:${image.guideAt.width}px;height:${image.guideAt.height}px"><span>${escape(manifest.guide.text)}</span></div>`
    : '';
  return zones + guide;
}

function page(manifest, image) {
  return template
    .replace('/*FONT_REGULAR*/', fontUrl('SourceSans3-Regular.ttf'))
    .replace('/*FONT_SEMIBOLD*/', fontUrl('SourceSans3-Semibold.ttf'))
    .replace('/*FONT_BOLD*/', fontUrl('SourceSans3-Bold.ttf'))
    .replace('/*WIDTH*/', String(image.width))
    .replace('/*HEIGHT*/', String(image.height))
    .replace('/*FONT_SIZE*/', String(image.fontSize ?? 19))
    .replace('/*LINE_HEIGHT*/', String(image.lineHeight ?? 1.36))
    .replace('/*LINE_GAP*/', String(image.lineGap ?? 5))
    .replace('/*LABEL_GAP*/', String(image.labelGap ?? 8))
    .replace('/*SECTION_GAP*/', String(image.sectionGap ?? 14))
    .replace('/*BODY*/', body(manifest, image));
}

// What a drawn page must hold to be kept: every zone's sections inside it, nothing written under the drawn button, nothing below the part
// of the image a popup shows, and the bundled font behind every glyph (CSS.getPlatformFontsForNode: the fonts the text was set in).
async function check(browserPage, image) {
  const layout = await browserPage.evaluate(() => {
    const box = (e) => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, right: r.right, bottom: r.bottom }; };
    return {
      fontsLoaded: [...document.fonts].map((f) => `${f.family}:${f.weight}:${f.status}`),
      zones: [...document.querySelectorAll('.zone')].map((z) => ({ scroll: z.scrollHeight, client: z.clientHeight, scrollWidth: z.scrollWidth, clientWidth: z.clientWidth })),
      lines: [...document.querySelectorAll('.line, .label')].map(box),
      guide: document.querySelector('.guide span') ? box(document.querySelector('.guide span')) : null,
    };
  });
  const problems = [];
  if (layout.fontsLoaded.some((f) => !f.endsWith(':loaded'))) problems.push(`fonts not loaded: ${layout.fontsLoaded.join(', ')}`);
  layout.zones.forEach((z, i) => {
    if (z.scroll > z.client || z.scrollWidth > z.clientWidth) problems.push(`zone ${i} overflows (${z.scroll} > ${z.client} or ${z.scrollWidth} > ${z.clientWidth})`);
  });
  if (image.guideAt) {
    const g = image.guideAt;
    const under = layout.lines.filter((l) => l.right > g.x && l.x < g.x + g.width && l.bottom > g.y && l.y < g.y + g.height);
    if (under.length > 0) problems.push(`${under.length} line(s) under the button's clickable box`);
    const s = layout.guide;
    if (!(s.x >= g.x && s.right <= g.x + g.width && s.y >= g.y && s.bottom <= g.y + g.height)) problems.push(`the drawn button leaves the clickable box: ${JSON.stringify(s)}`);
  }
  const shown = image.visibleHeight ?? image.height;
  const lowest = Math.max(...layout.lines.map((l) => l.bottom), layout.guide?.bottom ?? 0);
  if (lowest > shown) problems.push(`text down to ${lowest}px, the popup shows ${shown}px`);
  const cdp = await browserPage.context().newCDPSession(browserPage);
  await cdp.send('DOM.enable');
  await cdp.send('CSS.enable');
  const { root } = await cdp.send('DOM.getDocument', { depth: -1 });
  const elements = [];
  (function walk(node) {
    if (node.nodeType === 1) elements.push(node.nodeId);
    (node.children ?? []).forEach(walk);
  })(root);
  const families = new Set();
  let glyphs = 0;
  for (const nodeId of elements) {
    const { fonts } = await cdp.send('CSS.getPlatformFontsForNode', { nodeId });
    for (const font of fonts) {
      families.add(`${font.familyName}${font.isCustomFont ? '' : ' (system)'}`);
      glyphs += font.glyphCount;
    }
  }
  await cdp.detach();
  if (glyphs === 0) problems.push('no glyph was set at all');
  if ([...families].some((f) => !FONT_FAMILIES.includes(f))) problems.push(`glyphs set in other fonts: ${[...families].join(', ')}`);
  return { problems, glyphs, families: [...families] };
}

async function draw(browser, manifest, image) {
  const context = await browser.newContext({ viewport: { width: image.width, height: image.height }, deviceScaleFactor: 1 });
  const browserPage = await context.newPage();
  await browserPage.setContent(page(manifest, image), { waitUntil: 'load' });
  await browserPage.evaluate(() => Promise.all([document.fonts.ready, ...[...document.images].map((i) => i.decode())]));
  const verdict = await check(browserPage, image);
  const png = await browserPage.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: image.width, height: image.height } });
  await context.close();
  return { png, ...verdict };
}

const browser = await chromium.launch({
  headless: true,
  executablePath: process.env.FAQ_CHROME ?? process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
});
const browserVersion = browser.version();
const drawn = [];
let failed = false;
const names = manifests.flatMap((m) => m.images.map((i) => i.name));
if (new Set(names).size !== names.length) throw new Error(`an image name is drawn by two manifests: ${names.join(', ')}`);
try {
  // Thrown away: the browser's first page scales the dice another way than every page after it.
  await draw(browser, manifests[0], manifests[0].images[0]);
  for (const manifest of manifests) for (const image of manifest.images) {
    const first = await draw(browser, manifest, image);
    const second = await draw(browser, manifest, image);
    const same = first.png.equals(second.png);
    for (const problem of first.problems) console.log(`FAIL ${image.name}: ${problem}`);
    if (!same) console.log(`FAIL ${image.name}: two draws differ`);
    failed ||= first.problems.length > 0 || !same;
    console.log(`${first.problems.length === 0 && same ? 'ok  ' : 'FAIL'} ${image.name} ${image.width}x${image.height}: ${first.glyphs} glyphs in ${first.families.join(', ')}, sha256 ${sha256(first.png)}`);
    drawn.push({ manifest, image, png: first.png });
    // A look before anything is kept: FAQ_PREVIEW_DIR gets every first draw, kept or not.
    if (process.env.FAQ_PREVIEW_DIR) fs.writeFileSync(path.join(process.env.FAQ_PREVIEW_DIR, `${image.name}.png`), first.png);
  }
} finally {
  await browser.close();
}
if (failed) {
  console.log('nothing written');
  process.exit(1);
}

fs.mkdirSync(out, { recursive: true });
for (const manifest of manifests) {
  const images = {};
  for (const { image, png } of drawn.filter((d) => d.manifest === manifest)) {
    const file = path.join(out, `${image.name}.png`);
    fs.writeFileSync(file, png);
    images[image.name] = { file: relative(file), key: image.key, width: image.width, height: image.height, sha256: sha256(png) };
  }
  const sources = Object.fromEntries([manifest.file, ...SHARED].map((s) => [`tools/faq-images/${s}`, sha256(fs.readFileSync(path.join(here, s)))]));
  const lock = { about: 'Written by tools/faq-images/render.mjs: do not edit. The sha256 of the sources the images were drawn from, and of the images.', browser: browserVersion, sources, images };
  fs.writeFileSync(path.join(out, `${manifest.base}.lock.json`), `${JSON.stringify(lock, null, 2)}\n`);
  console.log(`wrote ${Object.keys(images).length} images and ${manifest.base}.lock.json to ${relative(out)}`);
}
