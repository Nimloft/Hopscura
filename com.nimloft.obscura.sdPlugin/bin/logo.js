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
  on:   { a: '#ff612b', b: '#fff4d9', c: '#221936', d: '#ffb071' },
  off:  { a: '#302f35', b: '#93919b', c: '#14131a', d: '#63616e' },
  busy: { a: '#261b22', b: '#594039', c: '#17121b', d: '#45322e' },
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
