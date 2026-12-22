'use strict';
// The hare in motion, for keys and dials while Hopscura works on a connection.
// One loop: it gallops, then hops onto the relay, onto the exit and back to the ground, like the VPN's two hops.
const { GRID, PALETTES } = require('./logo');

// Head and body come from the logo. Only the legs (rows 14 to 18) change.
const legs = (...rows) => [...GRID.slice(2, 14), ...rows].map((r) => r.padEnd(24, 'a'));
const STRETCH = GRID.slice(2, 19);
const GATHER = legs('aaaaabbbbbbbddbbbb', 'aaaaaabbbbbbdabbb', 'aaaaaaaabbbbbbbd', 'aaaaaaaaaabbbddd', '');
const LAND = legs('aaaabbbbbddddddbbbb', 'aabbbbbddaaaaaabbb', 'aabbbaaaaaaaaaaabb', 'aaddaaaaaaaaaaaabb', 'aaaaaaaaaaaaaaaadd');
const PUSH = legs('aaaaabbbbbddddddbbbb', 'aaaaabbbbdaaaaaaabbdd', 'aaaaabbbd', 'aaaaaabbb', 'aaaaaadd');

const RUN = [GATHER, PUSH, STRETCH, LAND];
const HOP = [PUSH, STRETCH, STRETCH, STRETCH, LAND, LAND];
const RUN_BEATS = 14;                     // then three hops of HOP.length beats
const BEATS = RUN_BEATS + 3 * HOP.length;
const STEP = 6;                           // pixels the ground moves per beat
const LEVELS = [0, 5, 9, 0];              // ground, relay, exit, ground
const ARC = 6;

// Where the hare is on a beat: its pose and how far it is off the ground.
function pose(beat) {
  const b = ((beat % BEATS) + BEATS) % BEATS;
  if (b < RUN_BEATS) return { grid: RUN[b % RUN.length], lift: b % RUN.length === 2 ? 3 : 0 };
  const hop = Math.floor((b - RUN_BEATS) / HOP.length), i = (b - RUN_BEATS) % HOP.length, t = i / HOP.length;
  return { grid: HOP[i], lift: Math.round(LEVELS[hop] + (LEVELS[hop + 1] - LEVELS[hop]) * t + ARC * 4 * t * (1 - t)) };
}

const rect = (x, y, w, h, fill) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" fill="${fill}"/>`;

// The nose is orange: the logo's dark one would vanish against the dark key.
function hare(grid, x, y, cell) {
  const out = [];
  grid.forEach((row, r) => {
    for (let c = 0; c < 24;) {
      let end = c + 1;
      while (end < 24 && row[end] === row[c]) end++;
      if (row[c] !== 'a') out.push(rect(x + c * cell, y + r * cell, (end - c) * cell, cell, row[c] === 'c' && c > 19 ? '#ff612b' : PALETTES.on[row[c]]));
      c = end;
    }
  });
  return out.join('');
}

// The whole scene for a key, 144 wide, standing on "ground".
function scene(beat, ground) {
  const b = ((beat % BEATS) + BEATS) % BEATS, loop = BEATS * STEP, feet = 52;
  let out = '';
  // Things on the ground move left and come round again.
  const at = (x, w, draw) => { const left = (((x - b * STEP) % loop) + loop) % loop; for (const p of [left, left - loop]) if (p < 144 && p + w > 0) out += draw(p); };
  for (let x = 0; x < loop; x += 32) at(x, 18, (p) => rect(p, ground, 18, 3, '#6b4b40'));
  [1, 2].forEach((n) => {
    const h = LEVELS[n], x = feet + (RUN_BEATS + n * HOP.length) * STEP - 15;
    at(x, 30, (p) => rect(p, ground - h, 30, h + 3, n === 1 ? '#ff612b' : '#55e3be') + rect(p + 4, ground - h + 3, 4, 3, '#221936'));
  });
  const p = pose(b);
  return out + hare(p.grid, feet - 36, ground - 17 * 3 - p.lift, 3);
}

// Just the hare, for the small space on a dial.
const runner = (beat, x, ground, cell) => { const p = pose(beat % RUN.length); return hare(p.grid, x, ground - 17 * cell - (p.lift ? cell : 0), cell); };

module.exports = { BEATS, pose, scene, runner };
