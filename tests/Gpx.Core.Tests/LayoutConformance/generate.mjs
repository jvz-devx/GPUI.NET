// Layout conformance corpus: generates flexbox and grid trees, lays them out in headless Chromium and writes each set with
// Chrome's boxes next to it (flex.json, grid.json, hand.json). LayoutConformanceTests lays the same trees out with Gpx's
// LayoutEngine and compares every box. Regenerating needs Chromium and Node; the test does not:
//
//   nix shell nixpkgs#chromium nixpkgs#nodejs --command node tests/Gpx.Core.Tests/LayoutConformance/generate.mjs
// Pass --seed N to generate a separate, temporary holdout instead of updating the checked-in cases.
//
// The trees, this script and the boxes are this repository's own work (Chromium only computes them). Each node is
// { direction, children, ...CSS properties }; lengths are CSS strings ('12px', '50%', 'auto'). A node with `words` is a leaf of
// inline boxes 10 px tall with those widths, which wraps like text but needs no font. `grid` holds CSS track lists.
// The random sets are seeded, so a rerun with the same Chromium reproduces them; a newer Chromium may move boxes, which
// the test then reports.
import fs from 'fs';
import os from 'os';
import path from 'path';
import { execFileSync } from 'child_process';
import { fileURLToPath } from 'url';

const args = process.argv.slice(2);
const seed = args.length ? Number(args[1]) : 1;
if (args.length && (args.length !== 2 || args[0] !== '--seed' || !Number.isSafeInteger(seed + 2) || seed < 1))
  throw new Error('usage: node generate.mjs [--seed POSITIVE_INTEGER]');
const here = args.length ? fs.mkdtempSync(path.join(os.tmpdir(), 'gpx-layout-holdout-'))
                         : path.dirname(fileURLToPath(import.meta.url));

function rng(seed) {
  let s = BigInt(seed);
  const next = () => { s ^= s << 13n; s &= (1n << 64n) - 1n; s ^= s >> 7n; s ^= s << 17n; s &= (1n << 64n) - 1n; return Number(s % 1000000n) / 1000000; };
  const r = { next };
  r.pick = a => a[Math.floor(next() * a.length)];
  r.chance = p => next() < p;
  r.int = (a, b) => a + Math.floor(next() * (b - a + 1));
  return r;
}

const px = v => `${v}px`, pct = v => `${v}%`, auto = 'auto';

// ---- random flexbox trees ----
function flexNode(r, opts, depth, isRoot) {
  const n = {};
  const len = p => r.chance(p) ? pct(r.pick([10, 25, 50, 75, 100])) : px(r.int(0, 120));
  if (!isRoot) {
    if (r.chance(0.3)) n.width = len(opts.pct ?? 0.25);
    if (r.chance(0.3)) n.height = len(opts.pct ?? 0.25);
    if (r.chance(0.15)) n.minWidth = len(opts.pct ?? 0.2);
    if (r.chance(0.15)) n.minHeight = len(opts.pct ?? 0.2);
    if (r.chance(0.15)) n.maxWidth = len(opts.pct ?? 0.2);
    if (r.chance(0.15)) n.maxHeight = len(opts.pct ?? 0.2);
    if (r.chance(0.4)) n.grow = r.pick([0, 1, 2, 3]);
    if (r.chance(0.4)) n.shrink = r.pick([0, 1, 2]);
    if (r.chance(0.3)) n.basis = r.chance(opts.pct ?? 0.3) ? pct(r.pick([25, 50])) : r.chance(0.2) ? auto : px(r.int(0, 100));
    if (r.chance(0.2)) n.alignSelf = r.pick(['flex-start', 'flex-end', 'center', 'stretch', 'start', 'end']);
    for (const m of ['marginTop', 'marginRight', 'marginBottom', 'marginLeft'])
      if (r.chance(0.15)) n[m] = r.chance(0.3) ? auto : r.chance(opts.pct ?? 0.15) ? pct(10) : px(r.int(0, 15));
    if (r.chance(opts.abs ?? 0.1)) {
      n.position = 'absolute';
      for (const m of ['top', 'right', 'bottom', 'left']) if (r.chance(0.4)) n[m] = r.chance(opts.pct ?? 0.2) ? pct(r.pick([10, 50])) : px(r.int(0, 30));
    }
    if (r.chance(opts.aspect ?? 0.05)) n.aspect = r.pick([0.5, 1, 2]);
  } else {
    n.width = px(r.int(150, 500));
    n.height = px(r.int(100, 400));
  }
  for (const p of ['paddingTop', 'paddingRight', 'paddingBottom', 'paddingLeft']) if (r.chance(0.15)) n[p] = r.chance(opts.pct ?? 0.15) ? pct(5) : px(r.int(0, 12));
  for (const b of ['borderTop', 'borderRight', 'borderBottom', 'borderLeft']) if (r.chance(0.1)) n[b] = r.int(1, 5);
  n.direction = r.pick(['row', 'column', 'row-reverse', 'column-reverse']);
  if (r.chance(0.4)) n.wrap = r.pick(['wrap', 'wrap-reverse', 'nowrap']);
  if (r.chance(0.5)) n.justify = r.pick(['flex-start', 'flex-end', 'center', 'space-between', 'space-around', 'space-evenly', 'start', 'end']);
  if (r.chance(0.5)) n.alignItems = r.pick(['flex-start', 'flex-end', 'center', 'stretch', 'start', 'end']);
  if (r.chance(0.3)) n.alignContent = r.pick(['flex-start', 'flex-end', 'center', 'stretch', 'space-between', 'space-around', 'space-evenly', 'start', 'end']);
  if (r.chance(0.25)) n.gapRow = r.int(0, 12);
  if (r.chance(0.25)) n.gapCol = r.int(0, 12);
  const kids = depth < (opts.depth ?? 3) ? r.int(isRoot ? 1 : 0, 4) : 0;
  n.children = [];
  if (kids === 0 && !isRoot && r.chance(opts.words ?? 0.5)) n.words = Array.from({ length: r.int(1, 6) }, () => r.int(5, 60));
  for (let i = 0; i < kids; i++) n.children.push(flexNode(r, opts, depth + 1, false));
  return n;
}

function flexSet() {
  const cases = [];
  // Deeper trees with text, then shallow trees where reverse directions, absolute items and aspect ratios are more common.
  const a = rng(seed), b = rng(seed + 1);
  for (let i = 0; i < 200; i++) cases.push({ name: `deep-${i}`, tree: flexNode(a, {}, 0, true) });
  for (let i = 0; i < 200; i++) cases.push({ name: `shallow-${i}`, tree: flexNode(b, { depth: 2, abs: 0.2, aspect: 0.1 }, 0, true) });
  return cases;
}

// ---- random grids (equal columns: repeat(n, minmax(0 | min-content | max-content, 1fr)); track lists are covered by the hand cases) ----
function gridSet() {
  const r = rng(seed + 2);
  const placement = tracks => {
    const x = r.next();
    if (x < 0.45) return null;
    if (x < 0.7) return { span: r.int(1, Math.max(1, tracks)) };
    if (x < 0.85) return { start: r.int(1, tracks) };
    const a = r.int(1, tracks), b = r.int(a + 1, tracks + 1);
    return { start: a, end: b };
  };
  const cases = [];
  for (let i = 0; i < 300; i++) {
    const cols = r.int(1, 4), rows = r.chance(0.4) ? r.int(1, 3) : 0;
    const min = () => r.pick(['0', 'min-content', 'max-content']);
    const root = { direction: 'row', width: px(r.int(150, 450)), grid: { cols: `repeat(${cols}, minmax(${min()}, 1fr))` }, children: [] };
    const rmin = min();
    if (rows) root.grid.rows = `repeat(${rows}, minmax(${rmin}, 1fr))`;
    if (r.chance(0.5)) root.height = px(r.int(100, 350));
    if (r.chance(0.4)) root.gapRow = r.int(0, 10);
    if (r.chance(0.4)) root.gapCol = r.int(0, 10);
    if (r.chance(0.3)) root.alignItems = r.pick(['start', 'end', 'center', 'stretch']);
    for (const p of ['paddingTop', 'paddingLeft']) if (r.chance(0.2)) root[p] = px(r.int(0, 10));
    const n = r.int(1, 8);
    for (let k = 0; k < n; k++) {
      const c = { direction: 'row', children: [] };
      if (r.chance(0.5)) c.words = Array.from({ length: r.int(1, 5) }, () => r.int(5, 70));
      if (r.chance(0.3)) c.width = px(r.int(0, 120));
      if (r.chance(0.4)) c.height = px(r.int(0, 60));
      if (r.chance(0.15)) c.marginLeft = px(r.int(0, 10));
      const gc = placement(cols); if (gc) c.gc = gc;
      if (r.chance(0.3)) { const gr = placement(Math.max(rows, 2)); if (gr) c.gr = gr; }
      root.children.push(c);
    }
    cases.push({ name: `grid-${i}`, tree: root });
  }
  return cases;
}

// ---- hand-written cases, one per behaviour ----
function handSet() {
  const N = (o, ...children) => ({ direction: 'row', ...o, children });
  const root = (o, ...k) => N({ width: px(300), height: px(100), ...o }, ...k);
  const G = (grid, o, ...children) => ({ direction: 'row', width: px(200), grid, ...o, children });
  const I = o => ({ direction: 'row', children: [], ...o });
  const box = (w, h, o) => N({ width: px(w), height: px(h), ...o });
  const c = {
    // Margins stay physical in reverse directions.
    'row-reverse justify flex-end margin-left': root({ direction: 'row-reverse', justify: 'flex-end' }, box(50, 20, { marginLeft: px(7) })),
    'row-reverse justify flex-start margin-right': root({ direction: 'row-reverse', justify: 'flex-start' }, box(50, 20, { marginRight: px(7) })),
    'row-reverse margin-right': root({ direction: 'row-reverse' }, box(50, 20, { marginRight: px(7) })),
    'row-reverse centred margin-left': root({ direction: 'row-reverse', justify: 'center' }, box(50, 20, { marginLeft: px(10) })),
    'row-reverse two items with margins': root({ direction: 'row-reverse' }, box(50, 20, { marginLeft: px(5), marginRight: px(11) }), box(40, 20, { marginLeft: px(3) })),
    'row-reverse margin-left auto': root({ direction: 'row-reverse' }, box(50, 20, { marginLeft: auto }), box(40, 20)),
    'row-reverse margin-right auto': root({ direction: 'row-reverse' }, box(50, 20, { marginRight: auto }), box(40, 20)),
    'column-reverse justify flex-end margin-top': root({ direction: 'column-reverse', justify: 'flex-end' }, box(50, 20, { marginTop: px(7) })),
    'column-reverse margin-bottom': root({ direction: 'column-reverse' }, box(50, 20, { marginBottom: px(9) }), box(50, 20, { marginTop: px(4) })),
    'column-reverse margin-top auto': root({ direction: 'column-reverse' }, box(50, 20, { marginTop: auto })),
    'row-reverse wrap margins': root({ direction: 'row-reverse', wrap: 'wrap', width: px(120) }, box(50, 20, { marginLeft: px(6) }), box(50, 20, { marginRight: px(8) }), box(50, 20, { marginLeft: px(2) })),
    // Absolutely positioned boxes.
    'absolute min-width beats width': root({}, N({ position: 'absolute', width: px(8), minWidth: px(50), height: px(10) })),
    'absolute max-height beats height': root({}, N({ position: 'absolute', width: px(10), height: px(40), maxHeight: px(15) })),
    'absolute min-width beats max-width': root({}, N({ position: 'absolute', width: px(20), minWidth: px(60), maxWidth: px(40), height: px(10) })),
    'absolute auto margins centre between insets': root({}, N({ position: 'absolute', left: px(0), right: px(0), marginLeft: auto, marginRight: auto, width: px(100), height: px(10) })),
    'absolute auto margin-left between insets': root({}, N({ position: 'absolute', left: px(0), right: px(0), marginLeft: auto, width: px(100), height: px(10) })),
    'absolute auto margins centre vertically': root({}, N({ position: 'absolute', top: px(0), bottom: px(0), marginTop: auto, marginBottom: auto, width: px(10), height: px(20) })),
    'absolute max-width between insets': root({}, N({ position: 'absolute', left: px(10), right: px(10), maxWidth: px(50), height: px(10) })),
    'absolute max-height between insets': root({}, N({ position: 'absolute', top: px(10), bottom: px(10), maxHeight: px(30), width: px(10) })),
    'absolute min-height between insets': root({}, N({ position: 'absolute', top: px(40), bottom: px(40), minHeight: px(35), width: px(10) })),
    'absolute static position centred': root({ justify: 'center', alignItems: 'center' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position flex-end': root({ justify: 'flex-end', alignItems: 'flex-end' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position column end': root({ direction: 'column', justify: 'end', alignItems: 'end' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position row-reverse': root({ direction: 'row-reverse' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position column-reverse': root({ direction: 'column-reverse' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position with padding': root({ paddingLeft: px(10), paddingTop: px(6), borderLeft: 3, justify: 'center' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute left inset with centred static top': root({ alignItems: 'center' }, N({ position: 'absolute', left: px(10), width: px(100), height: px(10) })),
    'absolute align-self overrides static position': root({ alignItems: 'center' }, N({ position: 'absolute', alignSelf: 'end', width: px(100), height: px(10) })),
    'absolute margins with static position': root({ justify: 'flex-end' }, N({ position: 'absolute', marginRight: px(12), marginTop: px(5), width: px(100), height: px(10) })),
    'absolute shrink-to-fit text': root({}, N({ position: 'absolute', left: px(5), words: [40, 30, 50] })),
    'absolute right inset and auto width text': root({}, N({ position: 'absolute', right: px(5), top: px(5), words: [40, 30] })),
    'absolute in grid static position': G({ cols: 'repeat(2, minmax(0, 1fr))' }, { height: px(100), alignItems: 'center' }, I({ height: px(20) }), I({ position: 'absolute', width: px(30), height: px(10) })),
    'absolute in padded grid static position': G({ cols: 'repeat(2, minmax(0, 1fr))' }, { height: px(100), paddingLeft: px(10), paddingTop: px(8), paddingBottom: px(4), alignItems: 'end' }, I({ height: px(20) }), I({ position: 'absolute', width: px(30), height: px(10) })),
    'absolute auto margins between non-zero insets': root({}, N({ position: 'absolute', left: px(20), right: px(40), marginLeft: auto, marginRight: auto, width: px(100), height: px(10) })),
    'absolute auto margins wider than the insets': root({}, N({ position: 'absolute', left: px(0), right: px(0), marginLeft: auto, marginRight: auto, width: px(400), height: px(10) })),
    'absolute auto margins taller than the insets': root({}, N({ position: 'absolute', top: px(0), bottom: px(0), marginTop: auto, marginBottom: auto, width: px(10), height: px(140) })),
    'absolute auto width with insets wider than the box keeps auto margins at 0': root({}, N({ position: 'absolute', left: px(150), right: px(150), marginLeft: auto, height: px(10) })),
    'absolute max-width between insets moves auto margins': root({}, N({ position: 'absolute', left: px(0), right: px(0), marginLeft: auto, marginRight: auto, maxWidth: px(80), height: px(10) })),
    'absolute static position space-evenly, wider than the container': root({ justify: 'space-evenly' }, N({ position: 'absolute', width: px(400), height: px(10) })),
    'absolute aspect-ratio from width': root({}, N({ position: 'absolute', width: px(60), aspect: 2 })),
    'absolute aspect-ratio between insets': root({}, N({ position: 'absolute', left: px(10), right: px(10), top: px(5), aspect: 4 })),
    'absolute percentage size, inset and margin': root({}, N({ position: 'absolute', width: pct(50), height: pct(20), left: pct(10), top: pct(10), marginLeft: pct(5) })),
    'stretch item with a set cross size under wrap-reverse': root({ wrap: 'wrap-reverse' }, N({ width: px(100), height: px(10) }), N({ width: px(50), maxHeight: px(30) })),
    'stretch item with a set cross size under column wrap-reverse': root({ direction: 'column', wrap: 'wrap-reverse' }, N({ width: px(40), height: px(10) })),
    'absolute static position under wrap-reverse': root({ wrap: 'wrap-reverse', alignItems: 'flex-start' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position centred, wider than the container': root({ justify: 'center' }, N({ position: 'absolute', width: px(400), height: px(10) })),
    'absolute static position space-between': root({ justify: 'space-between', alignItems: 'stretch' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position space-around': root({ justify: 'space-around' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    'absolute static position column-reverse justify end': root({ direction: 'column-reverse', justify: 'end', alignItems: 'center' }, N({ position: 'absolute', width: px(100), height: px(10) })),
    // Grid items spanning several tracks.
    'grid three rows, one item each': G({ cols: 'repeat(1, minmax(0, 1fr))', rows: 'repeat(3, minmax(0, 1fr))' }, {}, I({ height: px(25) }), I({ height: px(25) }), I({ height: px(25) })),
    'grid one item spanning three rows': G({ cols: 'repeat(1, minmax(0, 1fr))', rows: 'repeat(3, minmax(0, 1fr))' }, {}, I({ height: px(25), gr: { span: 3 } })),
    'grid min-content rows spanned by one item': G({ cols: 'repeat(1, minmax(0, 1fr))', rows: 'repeat(2, minmax(min-content, 1fr))' }, {}, I({ height: px(40), gr: { span: 2 } })),
    'grid implicit rows spanned with a gap': G({ cols: 'repeat(1, minmax(min-content, 1fr))' }, { gapRow: 5 }, I({ gr: { span: 1 } }), I({ height: px(54), width: px(39), gr: { span: 2 } })),
    'grid spanning item and a single-row item': G({ cols: 'repeat(2, minmax(0, 1fr))' }, {}, I({ height: px(60), gr: { span: 2 } }), I({ height: px(20) }), I({ height: px(10) })),
    'grid text spanning two min-content columns': G({ cols: 'repeat(2, minmax(min-content, 1fr))' }, { width: px(100) }, I({ words: [150, 20], gc: { span: 2 } }), I({ words: [10] })),
    'grid span over min-content columns fills the smaller column first': G({ cols: 'repeat(2, minmax(min-content, 1fr))' }, { width: px(100) },
      I({ width: px(60), height: px(10) }), I({ width: px(200), height: px(10), gc: { span: 2 }, gr: { start: 2 } }), I({ height: px(10), gc: { start: 2 }, gr: { start: 3 } })),
    'grid span over max-content rows fills the smaller row first': G({ cols: 'repeat(2, minmax(0, 1fr))', rows: 'repeat(2, minmax(max-content, 1fr))' }, {},
      I({ height: px(44) }), I({ height: px(100), gc: { start: 2 }, gr: { span: 2 } }), I({ gc: { start: 1 }, gr: { start: 2 } })),
    'grid span over implicit columns shares the extra equally': G({ cols: 'repeat(1, minmax(0, 1fr))' }, { width: px(100) },
      I({ width: px(60), height: px(10), gc: { start: 2 } }), I({ width: px(200), height: px(10), gc: { start: 2, end: 4 }, gr: { start: 2 } }), I({ height: px(10), gc: { start: 3 }, gr: { start: 3 } })),
    'grid text spanning two max-content columns, auto width': { ...G({ cols: 'repeat(2, minmax(max-content, 1fr))' }, {}, I({ words: [60, 50], gc: { span: 2 } }), I({ words: [20] }), I({ words: [30] })), width: undefined },
    // Track lists: fixed, auto, fr, minmax(), min-content and max-content tracks (finding 8).
    'tracks auto 1fr': G({ cols: 'auto 1fr' }, {}, I({ words: [60] }), I({ words: [30] })),
    'tracks auto 1fr, label wider than the grid': G({ cols: 'auto 1fr' }, {}, I({ words: [150, 100] }), I({ words: [40] })),
    'tracks auto 1fr, label wraps': G({ cols: 'auto 1fr' }, {}, I({ words: [120, 90] }), I({ words: [70] })),
    'tracks 200px sidebar and 1fr': G({ cols: '200px 1fr' }, { width: px(500) }, I({ words: [30] }), I({ words: [30] })),
    'tracks 200px and auto': G({ cols: '200px auto' }, { width: px(500) }, I({ words: [30] }), I({ words: [30] })),
    'tracks auto 100px auto': G({ cols: 'auto 100px auto' }, { width: px(300) }, I({ words: [20] }), I({ words: [10] }), I({ words: [30] })),
    'tracks 1fr 2fr': G({ cols: '1fr 2fr' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks 1fr 2fr, wide content in the 1fr': G({ cols: '1fr 2fr' }, { width: px(300) }, I({ words: [150] }), I({ words: [10] })),
    'tracks 0.5fr 0.5fr': G({ cols: '0.5fr 0.5fr' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks 0.25fr alone': G({ cols: '0.25fr' }, { width: px(300) }, I({ height: px(10) })),
    'tracks minmax(50px, 200px) twice': G({ cols: 'minmax(50px, 200px) minmax(50px, 200px)' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks minmax(50px, 200px) 1fr': G({ cols: 'minmax(50px, 200px) 1fr' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks minmax(50px, 100px) auto': G({ cols: 'minmax(50px, 100px) auto' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks minmax(100px, 1fr) 1fr': G({ cols: 'minmax(100px, 1fr) 1fr' }, { width: px(150) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks auto auto, constrained': G({ cols: 'auto auto' }, {}, I({ words: [100, 80] }), I({ words: [90, 60] })),
    'tracks min-content 1fr': G({ cols: 'min-content 1fr' }, { width: px(300) }, I({ words: [50, 40] }), I({ words: [10] })),
    'tracks max-content 1fr': G({ cols: 'max-content 1fr' }, { width: px(300) }, I({ words: [50, 40] }), I({ words: [10] })),
    'tracks 50% 1fr': G({ cols: '50% 1fr' }, { width: px(300) }, I({ height: px(10) }), I({ height: px(10) })),
    'tracks auto 1fr, auto width': { ...G({ cols: 'auto 1fr' }, {}, I({ words: [60] }), I({ words: [30] })), width: undefined },
    'tracks rows auto 1fr auto': G({ cols: '1fr', rows: 'auto 1fr auto' }, { height: px(200) }, I({ height: px(20) }), I({ height: px(30) }), I({ height: px(25) })),
    'tracks span over a fixed and an auto column': G({ cols: '100px auto' }, { width: px(400) }, I({ words: [10] }), I({ words: [20] }), I({ width: px(250), height: px(10), gc: { span: 2 } })),
    'tracks span over auto columns with different content': G({ cols: 'auto auto 1fr' }, { width: px(400) }, I({ words: [30, 30] }), I({ words: [10] }), I({ height: px(10) }), I({ width: px(150), height: px(10), gc: { span: 2 } })),
    'tracks span over min-content and max-content columns': G({ cols: 'min-content max-content 1fr' }, { width: px(400) }, I({ words: [20, 20] }), I({ words: [10, 10] }), I({ height: px(10) }), I({ width: px(120), height: px(10), gc: { span: 2 } })),
    'tracks span over auto and 2fr': G({ cols: 'auto 2fr 1fr' }, { width: px(300) }, I({ words: [30] }), I({ height: px(10) }), I({ height: px(10) }), I({ words: [200, 50], gc: { span: 2 } })),
    'tracks 100px 1fr, wide word in the 1fr': G({ cols: '100px 1fr' }, { width: px(300) }, I({ height: px(10) }), I({ words: [300] })),
    'tracks 100px 1fr, wide word in a min-width 0 item': G({ cols: '100px 1fr' }, { width: px(300) }, I({ height: px(10) }), I({ words: [300], minWidth: px(0) })),
    'tracks span over min-content 2fr and min-content 1fr': G({ cols: 'minmax(min-content, 2fr) minmax(min-content, 1fr)' }, { width: px(100) }, I({ words: [300], gc: { span: 2 } }), I({ height: px(10) }), I({ height: px(10) })),
    'tracks 1fr 2fr in a flex row': root({}, { ...G({ cols: '1fr 2fr' }, {}, I({ words: [60] }), I({ words: [30] })), width: undefined }),
    'tracks 1fr 2fr in a flex row narrower than the content': root({ width: px(50) }, { ...G({ cols: '1fr 2fr' }, {}, I({ words: [60] }), I({ words: [30] })), width: undefined }),
    'tracks 0.5fr 1fr in a flex row': root({}, { ...G({ cols: '0.5fr 1fr' }, {}, I({ words: [40] }), I({ words: [40] })), width: undefined }),
    'tracks implicit columns after a track list':G({ cols: '50px' }, { width: px(300) }, I({ height: px(10) }), I({ words: [40], gc: { start: 2 } }), I({ words: [20], gc: { start: 3 } })),
    'grid wrapping column-reverse item': { direction: 'row', width: px(332), height: px(338), alignItems: 'end', children: [
      { direction: 'column', wrap: 'wrap-reverse', children: [
        { direction: 'column', maxHeight: px(18), shrink: 0, marginLeft: auto, paddingTop: px(11), borderLeft: 4, words: [39, 46, 40, 25, 46, 12], children: [] }] }] },
    // flex-shrink is weighted by the inner (content-box) flex base size.
    'shrink weighted by inner base size': root({ width: px(100) }, box(80, 10, { paddingLeft: px(40) }), box(80, 10)),
    'shrink weighted by inner base size with border': root({ width: px(100) }, box(80, 10, { borderLeft: 5, paddingRight: px(15) }), box(80, 10), box(40, 10)),
    'shrink weighted by inner base size, column': root({ direction: 'column', height: px(100) }, box(10, 80, { paddingTop: px(30) }), box(10, 80)),
    // The flex base size includes padding and border (flex: 1 siblings, one padded).
    'flex 1 siblings, one padded': root({ width: px(200) }, N({ grow: 1, shrink: 1, basis: pct(0), height: px(10), paddingLeft: px(20), paddingRight: px(20) }), N({ grow: 1, shrink: 1, basis: pct(0), height: px(10) })),
    'flex 1 siblings, one bordered, column': root({ direction: 'column', height: px(200) }, N({ grow: 1, shrink: 1, basis: pct(0), width: px(10), borderTop: 5, paddingBottom: px(25) }), N({ grow: 1, shrink: 1, basis: pct(0), width: px(10) })),
    'zero basis with padding wider than the row': root({ width: px(60) }, N({ grow: 1, basis: px(0), height: px(10), paddingLeft: px(50) }), N({ grow: 1, basis: px(0), height: px(10), paddingLeft: px(30) })),
    // aspect-ratio with both sizes auto.
    'aspect-ratio with both sizes auto': root({ direction: 'column', height: px(300) }, N({ alignSelf: 'start', aspect: 0.5, shrink: 0 }, box(80, 34, { shrink: 0 }))),
    'aspect-ratio with both sizes auto in a row': root({ alignItems: 'start', height: px(300) }, N({ aspect: 2, shrink: 0 }, box(80, 10, { shrink: 0 }))),
    'aspect-ratio from width': root({ alignItems: 'start' }, N({ width: px(60), aspect: 2 })),
    'aspect-ratio from height': root({ alignItems: 'start' }, N({ height: px(40), aspect: 2 })),
    'aspect-ratio stretched in a column': root({ direction: 'column', height: px(300) }, N({ aspect: 3, shrink: 0 })),
    'aspect-ratio box shorter than its content in a row': root({ alignItems: 'start', height: px(300) }, N({ aspect: 4 / 3, shrink: 0 }, box(88, 93, { shrink: 0 }))),
    'aspect-ratio box shorter than its content in a column': root({ direction: 'column', height: px(300) }, N({ alignSelf: 'start', aspect: 4 / 3, shrink: 0 }, box(88, 93, { shrink: 0 }))),
    // Fit-content width of wrapping text (R14-FLEX C2).
    'fit-content text in an items-start column': root({ direction: 'column', alignItems: 'flex-start', width: px(160) }, I({ words: [60, 60, 60] })),
    'fit-content text with padding in an items-end column': root({ direction: 'column', alignItems: 'flex-end', width: px(160) }, I({ paddingLeft: px(10), words: [60, 60, 60] })),
    'fit-content text under a max-width': root({ direction: 'column', alignItems: 'flex-start' }, I({ maxWidth: px(100), words: [60, 60, 60] })),
    'fit-content absolutely positioned text with an inset': root({ width: px(150) }, I({ position: 'absolute', left: px(20), words: [60, 60, 60] })),
    'fit-content absolutely positioned menu in a narrow box': root({ height: px(200) }, N({ width: px(40) }, I({ position: 'absolute', top: px(10), direction: 'column', children: [I({ words: [40, 50] }), I({ words: [70, 30, 20] })] }))),
    // A flex base size from content is not clamped by the item's min/max (R14-FLEX C9).
    'content flex base size ignores min-width': root({}, I({ minWidth: px(100), grow: 1, words: [20] }), I({ grow: 1, words: [20] })),
    'content flex base size ignores max-width': root({}, I({ maxWidth: px(100), minWidth: px(0), words: [250] }), I({ minWidth: px(0), words: [250] })),
    'content flex base size ignores min-height, column': root({ direction: 'column', width: px(100), height: px(300) }, I({ minHeight: px(100), grow: 1 }), I({ grow: 1 })),
    // The automatic minimum size of aspect-ratio items (R14-FLEX C3).
    'aspect-ratio stretched in a narrow row keeps the ratio width': root({ width: px(150) }, N({ aspect: 2 })),
    'aspect-ratio stretched in a short column keeps the ratio height': root({ direction: 'column', width: px(100), height: px(30) }, N({ aspect: 2 })),
    'aspect-ratio with height 0 is as wide as its text': root({}, N({ height: px(0), aspect: 0.5, words: [50] })),
    'aspect-ratio stretched around wider content': root({ width: px(150) }, N({ aspect: 2 }, box(250, 10, { shrink: 0 }))),
    'aspect-ratio with a min-height, absolutely positioned': root({}, N({ position: 'absolute', aspect: 2, minHeight: px(40) })),
    'aspect-ratio with a min-height under flex-start': root({ alignItems: 'flex-start' }, N({ aspect: 2, minHeight: px(30) })),
    // Overflowing space-around and space-evenly pack at the start edge, also in reverse (R14-FLEX C7).
    'space-around overflowing a row-reverse': root({ direction: 'row-reverse', justify: 'space-around', width: px(100) }, box(80, 10, { shrink: 0 }), box(60, 10, { shrink: 0 })),
    'space-evenly overflowing a column-reverse': root({ direction: 'column-reverse', justify: 'space-evenly', height: px(50) }, box(10, 40, { shrink: 0 }), box(10, 30, { shrink: 0 })),
    'align-content space-around with overflowing wrap-reverse lines': root({ wrap: 'wrap-reverse', alignContent: 'space-around', width: px(100), height: px(30) }, box(80, 20), box(80, 20)),
    'align-content space-evenly with overflowing lines': root({ wrap: 'wrap', alignContent: 'space-evenly', width: px(100), height: px(30) }, box(80, 20), box(80, 20)),
    // A percentage flex-basis is content while its column's height is found (R14-FLEX C6).
    'percentage basis in a content-sized column ignores the height': root({ direction: 'column', width: px(160), height: px(190) }, N({ direction: 'column' }, N({ height: px(120), basis: '50%' }))),
    'percentage basis in a content-sized column takes the content': root({ direction: 'column', height: px(300) }, N({ direction: 'column', shrink: 0 }, N({ direction: 'column', height: px(100), basis: '25%', shrink: 0 }, box(10, 40, { shrink: 0 })))),
    'percentage basis with aspect-ratio in a content-sized column': root({ alignItems: 'flex-start', height: px(290) }, N({ direction: 'column', width: px(50) }, N({ basis: '25%', aspect: 1 }))),
    // A percentage height in a flex item whose height is not definite acts as auto (R14-FLEX C4a).
    'h-full divider in an items-center row item': root({ height: px(200), alignItems: 'center' }, N({}, box(20, 40, { shrink: 0 }), N({ width: px(1), height: '100%' }))),
    'percentage height in an item with only a min-height': root({ height: px(200), alignItems: 'center' }, N({ direction: 'column', minHeight: px(100) }, box(20, 40, { shrink: 0 }), N({ width: px(10), height: '50%' }))),
    'percentage min-height in an items-center row item': root({ height: px(200), alignItems: 'center' }, N({ direction: 'column' }, box(20, 40, { shrink: 0 }), N({ width: px(10), minHeight: '50%' }))),
    'percentage max-height in an items-center row item': root({ height: px(200), alignItems: 'center' }, N({ direction: 'column' }, box(20, 40, { shrink: 0 }), N({ width: px(10), height: px(60), maxHeight: '50%' }))),
    'percentage height in a column the item stretches': root({ height: px(200), alignItems: 'center' }, N({}, box(20, 40, { shrink: 0 }), N({ direction: 'column' }, N({ width: px(10), height: '50%' })))),
    'percentage height in an item with a definite basis': root({ height: px(200), alignItems: 'flex-start' }, N({ direction: 'column' }, N({ direction: 'column', basis: px(100) }, box(20, 40, { shrink: 0 }), N({ width: px(10), height: '50%' })))),
    'percentage height in an aspect-ratio item': root({ height: px(350), alignItems: 'flex-end' }, N({ aspect: 1 }, N({ height: '75%', minWidth: px(120) }))),
    // The cross size an item is aligned by is at least its padding + border (R14-FLEX C8).
    'width 0 with padding centred in a column': root({ direction: 'column', alignItems: 'center' }, N({ width: px(0), paddingRight: px(10) })),
    'height 0 with a border at flex-end': root({ alignItems: 'flex-end' }, N({ width: px(10), height: px(0), borderBottom: 5 })),
    'max-height 0 with padding, absolutely positioned': root({ height: px(300) }, N({ maxHeight: px(0), position: 'absolute', paddingBottom: px(10) })),
    'text with a max-width below its padding': root({ direction: 'column', alignItems: 'flex-start' }, I({ maxWidth: px(4), paddingLeft: px(10), words: [30] })),
    'stretched into a 0 px line with padding': root({ height: px(0) }, N({ width: px(10), paddingTop: px(6) })),
    // A content-sized row sums its items' max-content contributions, which ignore a definite flex-basis (R14-FLEX C1).
    'definite basis in a content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({}, N({ basis: px(70) }, I({ words: [20] })), N({}, I({ words: [30] })))),
    'definite basis that cannot shrink in a content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({}, N({ basis: px(70), shrink: 0 }, I({ words: [30] })))),
    'zero basis that grows in a content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({}, N({ basis: px(0), grow: 1 }, I({ words: [30, 30] })), box(20, 10))),
    'definite basis in a fit-content row narrower than its content': root({ direction: 'column', alignItems: 'flex-start', width: px(40) }, N({}, N({ basis: px(70) }, I({ words: [30, 30] })))),
    'definite basis in a wrapping content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({ wrap: 'wrap', gapCol: 5 }, N({ basis: px(70) }, I({ words: [20] })), N({ basis: px(70) }, I({ words: [20] })))),
    'small basis caps an item that cannot grow in a content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({}, N({ basis: px(20) }, I({ words: [30, 30] })))),
    'small basis in a wrapping content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({ wrap: 'wrap' }, N({ basis: px(10) }, I({ words: [20, 20] })), N({ basis: px(10) }, I({ words: [20, 20] })))),
    'zero basis with a width in a wrapping content-sized row': root({ direction: 'column', alignItems: 'flex-start' }, N({ wrap: 'wrap' }, N({ basis: px(0), width: px(80) }))),
    'definite basis in a row item measured at its min-content': root({ width: px(30), alignItems: 'flex-start' }, N({}, N({ basis: px(70) }, I({ words: [20] }))), box(40, 0, { shrink: 0 })),
    'definite basis in a max-content row item': root({ alignItems: 'flex-start' }, N({}, N({ basis: px(70), grow: 1 }, I({ words: [20] })))),
    // Controls: plain flex behaviour that matches today.
    'align-self start under a top border': root({ borderTop: 1, alignItems: 'start' }, box(32, 50, { alignSelf: 'start', marginTop: px(8) })),
    'shrink stops at the min-content of text': root({ width: px(100) }, N({ words: [60, 60] }), box(80, 10, { shrink: 1 })),
    'space-between with one item': root({ justify: 'space-between' }, box(50, 10)),
    'centre with negative free space': root({ justify: 'center' }, box(400, 10, { shrink: 0 })),
    'space-around with negative free space': root({ justify: 'space-around' }, box(400, 10, { shrink: 0 })),
    'align-content centre with overflowing lines': root({ wrap: 'wrap', alignContent: 'center', height: px(30) }, box(200, 20), box(200, 20)),
  };
  return Object.entries(c).map(([name, tree]) => {
    if (tree.width === undefined) delete tree.width;
    return { name, tree };
  });
}

// ---- Chromium ----
function layOut(cases) {
  const html = `<!doctype html><html><head><style>*{box-sizing:border-box;margin:0;padding:0;border:0 solid}body{margin:0}
.n{display:flex;position:relative;flex-shrink:1;flex-grow:0}.w{display:block;font-size:0;line-height:0}.w>span{display:inline-block;height:10px;vertical-align:top}</style></head>
<body><pre id=out></pre><script>
const cases = ${JSON.stringify(cases.map(c => c.tree))};
const res = [];
for (const c of cases) {
  const host = document.createElement('div'); host.style.cssText = 'position:absolute;left:0;top:0;width:2000px;height:2000px';
  document.body.appendChild(host);
  const els = [];
  const build = (n, parent) => {
    const e = document.createElement('div'); e.className = n.words ? 'n w' : 'n'; const st = e.style;
    for (const k of ['width','height','minWidth','minHeight','maxWidth','maxHeight','marginTop','marginRight','marginBottom','marginLeft','paddingTop','paddingRight','paddingBottom','paddingLeft','top','right','bottom','left']) if (n[k]) st[k] = n[k];
    for (const k of ['borderTop','borderRight','borderBottom','borderLeft']) if (n[k]) st[k+'Width'] = n[k] + 'px';
    if (n.basis) st.flexBasis = n.basis;
    if (n.grow !== undefined) st.flexGrow = n.grow;
    if (n.shrink !== undefined) st.flexShrink = n.shrink;
    if (n.alignSelf) st.alignSelf = n.alignSelf;
    if (n.position) st.position = n.position;
    if (n.aspect) st.aspectRatio = n.aspect;
    if (!n.words) {
      st.flexDirection = n.direction; if (n.wrap) st.flexWrap = n.wrap; if (n.justify) st.justifyContent = n.justify;
      if (n.alignItems) st.alignItems = n.alignItems; if (n.alignContent) st.alignContent = n.alignContent;
    }
    if (n.gapRow !== undefined) st.rowGap = n.gapRow + 'px'; if (n.gapCol !== undefined) st.columnGap = n.gapCol + 'px';
    if (n.grid) { st.display = 'grid'; st.gridTemplateColumns = n.grid.cols; if (n.grid.rows) st.gridTemplateRows = n.grid.rows; }
    const P = p => p.span ? 'span ' + p.span : p.end ? p.start + ' / ' + p.end : '' + p.start;
    if (n.gc) st.gridColumn = P(n.gc);
    if (n.gr) st.gridRow = P(n.gr);
    if (n.words) for (const w of n.words) { const sp = document.createElement('span'); sp.style.width = w + 'px'; e.appendChild(sp); }
    parent.appendChild(e); els.push(e);
    for (const k of n.children) build(k, e);
  };
  build(c, host);
  const o = els[0].getBoundingClientRect();
  res.push(els.map(e => { const r = e.getBoundingClientRect(); return [r.left - o.left, r.top - o.top, r.width, r.height].map(v => Math.round(v * 1000) / 1000); }));
  host.remove();
}
document.getElementById('out').textContent = JSON.stringify(res);
</script></body></html>`;
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'gpx-layout-'));
  const page = path.join(dir, 'page.html');
  fs.writeFileSync(page, html);
  const out = execFileSync('chromium', ['--headless', '--disable-gpu', '--no-sandbox', '--user-data-dir=' + path.join(dir, 'profile'), '--dump-dom', 'file://' + page],
    { maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'ignore'] }).toString();
  fs.rmSync(dir, { recursive: true, force: true });
  const m = out.match(/<pre id="out">([\s\S]*?)<\/pre>/);
  if (!m) throw new Error('Chromium printed no result');
  return JSON.parse(m[1].replace(/&quot;/g, '"'));
}

const chrome = execFileSync('chromium', ['--version']).toString().trim();
for (const [set, make] of [['hand', handSet], ['flex', flexSet], ['grid', gridSet]]) {
  const cases = make();
  const boxes = layOut(cases);
  const lines = cases.map((c, i) => '  ' + JSON.stringify({ name: c.name, tree: c.tree, boxes: boxes[i] }));
  fs.writeFileSync(path.join(here, set + '.json'), `{"chrome": ${JSON.stringify(chrome)}, "cases": [\n${lines.join(',\n')}\n]}\n`);
  console.log(`${set}: ${cases.length} cases`);
}
if (args.length) console.log(`GPX_LAYOUT_HOLDOUT=${here}`);
