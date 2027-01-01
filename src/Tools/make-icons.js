'use strict';
// Draws the plugin's PNG icons from the original Hopscura hare grid. Run: node src/Tools/make-icons.js
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');
const { GRID, PALETTES } = require('../../com.nimloft.obscura.sdPlugin/bin/logo');

const OUT = path.join(__dirname, '..', '..', 'com.nimloft.obscura.sdPlugin', 'imgs');

const CRC = new Int32Array(256).map((_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c;
});
function crc32(buf) {
  let c = -1;
  for (const b of buf) c = CRC[(c ^ b) & 0xff] ^ (c >>> 8);
  return (c ^ -1) >>> 0;
}
function chunk(type, data) {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
function png(size, rgba) {
  const head = Buffer.alloc(13);
  head.writeUInt32BE(size, 0); head.writeUInt32BE(size, 4);
  head[8] = 8; head[9] = 6; // 8-bit RGBA
  const raw = Buffer.alloc(size * (size * 4 + 1));
  for (let y = 0; y < size; y++) rgba.copy(raw, y * (size * 4 + 1) + 1, y * size * 4, (y + 1) * size * 4);
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head),
    chunk('IDAT', zlib.deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}
const hex = (h) => [parseInt(h.slice(1, 3), 16), parseInt(h.slice(3, 5), 16), parseInt(h.slice(5, 7), 16)];

// Area-averaged so sizes that are not a multiple of 24 stay sharp. radius > 0 rounds the corners.
function draw(size, palette, radius = 0) {
  const ss = 8, out = Buffer.alloc(size * size * 4);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    let r = 0, g = 0, b = 0, a = 0;
    for (let j = 0; j < ss; j++) for (let i = 0; i < ss; i++) {
      const fx = (x + (i + 0.5) / ss) / size, fy = (y + (j + 0.5) / ss) / size;
      if (radius) {
        const cx = Math.min(Math.max(fx, radius), 1 - radius), cy = Math.min(Math.max(fy, radius), 1 - radius);
        if ((fx - cx) ** 2 + (fy - cy) ** 2 > radius * radius) continue;
      }
      const c = hex(palette[GRID[Math.floor(fy * 24)][Math.floor(fx * 24)]]);
      r += c[0]; g += c[1]; b += c[2]; a++;
    }
    const o = (y * size + x) * 4;
    if (a) { out[o] = r / a; out[o + 1] = g / a; out[o + 2] = b / a; }
    out[o + 3] = Math.round(255 * a / (ss * ss));
  }
  return png(size, out);
}

function write(rel, size, palette, radius) {
  const file = path.join(OUT, rel);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, draw(size, palette, radius));
  console.log(rel, size);
}

write('keys/off.png', 72, PALETTES.off);
write('keys/off@2x.png', 144, PALETTES.off);
write('actions/connect.png', 20, PALETTES.on, 0.2);
write('actions/connect@2x.png', 40, PALETTES.on, 0.2);
write('actions/picker.png', 20, PALETTES.on, 0.2);
write('actions/picker@2x.png', 40, PALETTES.on, 0.2);
write('category.png', 28, PALETTES.on, 0.2);
write('category@2x.png', 56, PALETTES.on, 0.2);
write('plugin.png', 256, PALETTES.on, 0.2);
write('plugin@2x.png', 512, PALETTES.on, 0.2);

// Windows can select a native size for the taskbar, tray or Explorer.
const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
const header = Buffer.alloc(6 + 16 * sizes.length);
header.writeUInt16LE(1, 2);
header.writeUInt16LE(sizes.length, 4);
let offset = header.length;
const images = sizes.map((size, i) => {
  const frame = draw(size, PALETTES.on, 0.2);
  const pos = 6 + 16 * i;
  header[pos] = header[pos + 1] = size === 256 ? 0 : size;
  header.writeUInt16LE(1, pos + 4);
  header.writeUInt16LE(32, pos + 6);
  header.writeUInt32LE(frame.length, pos + 8);
  header.writeUInt32LE(offset, pos + 12);
  offset += frame.length;
  return frame;
});
fs.writeFileSync(path.join(__dirname, '..', 'App', 'Hopscura.ico'), Buffer.concat([header, ...images]));
