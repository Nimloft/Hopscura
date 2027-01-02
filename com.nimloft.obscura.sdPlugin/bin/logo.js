'use strict';
// Hopscura leaping hare. One grid drives the Windows icon, key faces and dials.
const GRID = [
  'aaaaaaaaaaaaaaaaaaaaaaaa',
  'aaaaaaaaaaaaaaaaaaaaaaaa',
  'aaaaaaaaaabbbaaaaaaaaaaa',
  'aaaaaaaaaabbbbaaaaaaaaaa',
  'aaaaaaaaaaabbbbaaaaaaaaa',
  'aaaaabbbbaaabbbbaaaaaaaa',
  'aaaaaabbbbbbbbbbbbbaaaaa',
  'aaaaaaaddbbbbbbbbbbbaaaa',
  'aaaaaaaaaaabbbbbbccbbaaa',
  'aaaaaabbbbbbbbbbbccbbcaa',
  'aaaaabbbbbbbbbbbbbbbbbaa',
  'aabbabbbbbbbbbbbbbbbbaaa',
  'aabbbbbbbbbbbbbbddddaaaa',
  'aaadbbbbbbbbbbbbbbbaaaaa',
  'aaaaabbbbbdddddabbbbaaaa',
  'aaaabbbbddaaaaaaaabbbaaa',
  'aaabbbbaaaaaaaaaaaaddaaa',
  'aabbbaaaaaaaaaaaaaaaaaaa',
  'aaddaaaaaaaaaaaaaaaaaaaa',
  'aaaaaccaaccccccccaaccaaa',
  'aaaaaaaaaaaaaaaaaaaaaaaa',
  'aaaaaaaaaaaaaaaaaaaaaaaa',
  'aaaaaaaaaaaaaaaaaaaaaaaa',
  'aaaaaaaaaaaaaaaaaaaaaaaa',
];
const PALETTES = {
  on:   { a: '#ff6a33', b: '#fff4d9', c: '#000000', d: '#ffb98c' },
  off:  { a: '#2a2827', b: '#a8a29a', c: '#000000', d: '#6b6660' },
  busy: { a: '#1b1918', b: '#6b6660', c: '#000000', d: '#45413d' },
};

// One <rect> per horizontal run of a colour, so the image stays small.
function logoRects(palette, size, offset = 0) {
  const cell = size / 24;
  const out = [`<rect x="${offset}" y="${offset}" width="${size}" height="${size}" fill="${palette.a}"/>`];
  GRID.forEach((row, y) => {
    let x = 0;
    while (x < 24) {
      const k = row[x];
      let end = x + 1;
      while (end < 24 && row[end] === k) end++;
      if (k !== 'a') {
        out.push(`<rect x="${(offset + x * cell).toFixed(2)}" y="${(offset + y * cell).toFixed(2)}" ` +
          `width="${((end - x) * cell).toFixed(2)}" height="${cell.toFixed(2)}" fill="${palette[k]}"/>`);
      }
      x = end;
    }
  });
  return out.join('');
}

module.exports = { GRID, PALETTES, logoRects };
