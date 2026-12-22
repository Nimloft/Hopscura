'use strict';
// Key images (144x144) and the Stream Deck + touch strip panel (200x100), as SVG.
// The Stream Deck app scales them to each device.
const { PALETTES, logoRects } = require('./logo');
const { scene, runner } = require('./hop');

const S = 144;
const FONT = 'font-family="Segoe UI" font-weight="bold"';
const ORANGE = '#ff6025';
const AMBER = '#ffb020';
const RED = '#ff5a4f';

function esc(t) {
  return String(t == null ? '' : t).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
}

function fit(t, max) {
  t = String(t == null ? '' : t);
  return t.length > max ? t.slice(0, max - 1) + '\u2026' : t;
}

function svg(body, w = S, h = S) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" shape-rendering="crispEdges">${body}</svg>`;
}

function text(x, y, size, fill, value, extra = '', anchor = 'middle') {
  return `<text x="${x}" y="${y}" font-size="${size}" fill="${fill}" ${FONT} text-anchor="${anchor}" ${extra} shape-rendering="auto">${esc(value)}</text>`;
}

function bar(y, width, p, color = ORANGE, h = 6) {
  p = Math.max(0, Math.min(1, p || 0));
  return `<rect x="0" y="${y}" width="${width}" height="${h}" fill="#ffffff" fill-opacity="0.12"/>` +
    (p > 0 ? `<rect x="0" y="${y}" width="${(width * p).toFixed(1)}" height="${h}" fill="${color}"/>` : '');
}

/*
 * Key views (view.mode):
 *   on         connected: full-colour logo, optionally a badge with country and latency (view.badge, view.slow)
 *   off        disconnected: greyed-out, dark logo
 *   connecting Obscura is connecting or retrying on its own: amber band, pulsing (view.pulse)
 *   busy       a run is working: dimmed logo, stage label, timer, details, progress bar
 *   ok         just connected: full logo with the result along the bottom
 *              With view.beat the hare runs and hops in "busy" and "connecting" (hop.js).
 *   graph      latency over the last ten minutes: view.value, view.graph (ms per check, null for a failed one)
 *   error      something failed: dark logo with a short message (view.label, view.lines, view.color)
 */
const NIGHT = '<rect width="144" height="144" fill="#1a1219"/>';
function renderKey(view) {
  if (Number.isFinite(view.beat) && view.mode === 'connecting') {
    return svg(NIGHT + scene(view.beat, 96) + text(72, 128, 17, AMBER, view.label || 'CONNECTING', 'letter-spacing="1"'));
  }
  if (Number.isFinite(view.beat) && view.mode === 'busy') {
    return svg(NIGHT + scene(view.beat, 90) +
      text(72, 19, 16, view.labelColor || ORANGE, fit(view.label, 12), 'letter-spacing="1"') +
      text(139, 48, 16, '#ffffff', view.timer, '', 'end') +
      text(72, 114, 18, '#ffffff', fit(view.line1, 13)) +
      text(72, 131, 14, '#c9c2bf', fit(view.line2, 18)) +
      bar(138, S, view.progress));
  }
  switch (view.mode) {
    case 'on': {
      let body = logoRects(PALETTES.on, S);
      if (view.badge) {
        const color = view.slow ? AMBER : '#ffffff';
        body += `<rect x="0" y="114" width="${S}" height="30" fill="#000000" fill-opacity="0.72"/>` +
          text(72, 136, 19, color, fit(view.badge, 14));
      }
      return svg(body);
    }
    case 'connecting':
      return svg(
        logoRects(view.pulse ? PALETTES.on : PALETTES.off, S) +
        `<rect x="0" y="104" width="${S}" height="40" fill="#000000" fill-opacity="0.75"/>` +
        text(72, 130, 17, AMBER, view.label || 'CONNECTING', 'letter-spacing="1"'));
    case 'ok':
      return svg(
        logoRects(PALETTES.on, S) +
        `<rect x="0" y="100" width="${S}" height="44" fill="#000000" fill-opacity="0.78"/>` +
        text(72, 121, 20, '#ffffff', view.line1) +
        text(72, 139, 14, '#ffc7b2', fit(view.line2, 18)));
    case 'busy':
      return svg(
        logoRects(PALETTES.busy, S) +
        `<rect x="0" y="0" width="${S}" height="${S}" fill="#000000" fill-opacity="0.35"/>` +
        text(72, 27, 16, view.labelColor || ORANGE, fit(view.label, 12), 'letter-spacing="1"') +
        text(72, 76, 40, '#ffffff', view.timer) +
        text(72, 106, 19, '#ffffff', fit(view.line1, 13)) +
        text(72, 127, 14, '#c9c2bf', fit(view.line2, 18)) +
        bar(138, S, view.progress));
    case 'graph': {
      const color = view.slow ? AMBER : '#55e3be';
      const points = view.graph.slice(-30), peak = Math.max(50, ...points.filter(Number.isFinite));
      return svg(NIGHT +
        text(72, 22, 14, color, view.label, 'letter-spacing="1"') +
        text(72, 53, view.value.length > 7 ? 24 : 29, '#ffffff', view.value) +
        '<rect x="12" y="116" width="120" height="2" fill="#ffffff" fill-opacity="0.14"/>' +
        // The newest check is on the right, so the graph moves left as it fills.
        points.map((v, i) => {
          const h = v == null ? 6 : Math.max(3, Math.round(v * 50 / peak));
          return `<rect x="${12 + (30 - points.length + i) * 4}" y="${116 - h}" width="3" height="${h}" fill="${v == null ? RED : color}"/>`;
        }).join('') +
        text(72, 136, 14, '#c9c2bf', fit(view.footer, 17)));
    }
    case 'error':
      return svg(
        logoRects(PALETTES.busy, S) +
        `<rect x="0" y="0" width="${S}" height="${S}" fill="#000000" fill-opacity="0.45"/>` +
        text(72, 40, 20, view.color || RED, view.label || 'FAILED', 'letter-spacing="1"') +
        (view.lines || []).slice(0, 4).map((l, i) => text(72, 70 + i * 19, 15, '#ffffff', l)).join(''));
    default:
      return svg(logoRects(PALETTES.off, S));
  }
}

/*
 * Touch strip panel for the dial, 200x100.
 *   list     view.exits [{server, city, country, ms}], view.selected, view.current (exit id), view.age
 *   busy     like the key's busy view, laid out wide
 *   message  view.title, view.lines
 */
const W = 200, H = 100;
function renderStrip(view) {
  const logo = (palette) => `<g transform="translate(6 6)">${logoRects(palette, 22)}</g>`;
  if (view.mode === 'busy') {
    const moving = Number.isFinite(view.beat);
    return svg(
      (moving ? runner(view.beat, 0, 39, 2) : logo(PALETTES.on)) +
      text(moving ? 50 : 36, 23, 14, view.labelColor || ORANGE, fit(view.label, 16), 'letter-spacing="1"', 'start') +
      text(194, 23, 14, '#ffffff', view.timer, '', 'end') +
      text(100, 62, 24, '#ffffff', fit(view.line1, 14)) +
      text(100, 84, 13, '#c9c2bf', fit(view.line2, 26)) +
      bar(94, W, view.progress), W, H);
  }
  if (view.mode === 'dashboard') {
    const accent = view.color || '#55e3be';
    let body = '<rect width="200" height="100" rx="8" fill="#10171e"/>' +
      text(10,19,12,accent,fit(view.title,20),'letter-spacing="1"','start') +
      text(190,19,11,'#99acbd',view.index,'','end') +
      text(10,46,19,'#ffffff',fit(view.value,17),'','start');
    if(view.graph){
      const peak = Math.max(50,...view.graph.filter(Number.isFinite));
      body += view.graph.map((v,i)=>{
        const h = v==null ? 4 : Math.max(2,Math.round(v*23/peak));
        return `<rect x="${10+i*6}" y="${77-h}" width="4" height="${h}" rx="1" fill="${v==null?RED:accent}"/>`;
      }).join('');
    } else body+=text(10,68,14,'#bed1df',fit(view.detail,23),'','start');
    return svg(body+text(10,92,12,'#99acbd',fit(view.footer,27),'','start'),W,H);
  }
  if (view.mode === 'message') {
    return svg(
      logo(view.dim ? PALETTES.off : PALETTES.on) +
      text(36, 23, 14, view.color || ORANGE, fit(view.title, 18), 'letter-spacing="1"', 'start') +
      (view.lines || []).slice(0, 3).map((l, i) => text(100, 52 + i * 19, 14, '#ffffff', fit(l, 26))).join(''), W, H);
  }
  // list: header, then three rows centred on the selection
  const exits = view.exits || [];
  const sel = Math.max(0, Math.min(exits.length - 1, view.selected || 0));
  const first = Math.max(0, Math.min(exits.length - 3, sel - 1));
  let body = logo(view.connected ? PALETTES.on : PALETTES.off) +
    text(36, 23, 13, ORANGE, view.title || 'FASTEST EXITS', 'letter-spacing="1"', 'start') +
    text(194, 23, 12, '#8f8f8f', view.age || '', '', 'end');
  for (let i = 0; i < 3 && first + i < exits.length; i++) {
    const n = first + i, x = exits[n], y = 34 + i * 22;
    const on = n === sel;
    if (on) body += `<rect x="2" y="${y}" width="196" height="21" rx="4" fill="${ORANGE}"/>`;
    const fg = on ? '#000000' : '#ffffff';
    const current = view.current && x.id === view.current;
    body += text(10, y + 16, 13, on ? '#000000' : '#8f8f8f', `${n + 1}`, '', 'start') +
      text(26, y + 16, 13, fg, x.country || '', '', 'start') +
      text(50, y + 16, 13, fg, fit(x.city, 11) + (x.server ? ' ' + String(x.server).split('-').pop() : '') + (current ? ' \u25CF' : ''), '', 'start') +
      text(194, y + 16, 13, fg, x.ms != null ? `${x.ms} ms` : '', '', 'end');
  }
  return svg(body, W, H);
}

// Split a message into short lines.
function wrap(message, width = 15, lines = 4) {
  const words = String(message || '').replace(/\s+/g, ' ').trim().split(' ');
  const out = [];
  let cur = '';
  for (const w of words) {
    if (!cur) cur = w;
    else if ((cur + ' ' + w).length <= width) cur += ' ' + w;
    else { out.push(cur); cur = w; }
    if (out.length === lines) break;
  }
  if (cur && out.length < lines) out.push(cur);
  return out.map((l) => fit(l, width + 1));
}

function dataUrl(svgText) {
  return 'data:image/svg+xml;base64,' + Buffer.from(svgText, 'utf8').toString('base64');
}

module.exports = { renderKey, renderStrip, wrap, fit, dataUrl };
