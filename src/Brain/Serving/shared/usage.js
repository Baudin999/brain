// The figures of what brain costs, in words that fit a tile, for the usage components both windows draw: a count of
// tokens, a share, a length of time, the tokens an agent read and moved, and the cache hit rate. A usage is the
// server's { input, output, cacheWrite, cacheRead, turns, turnMs, compactions }. No money: no price of a token is
// known.

// A count in words that fit a tile: 1.2M, 40k, 812. Under ten of a unit it keeps a decimal.
export function tokens(count) {
  if (count >= 1e6) return `${(count / 1e6).toFixed(digitsFor(count, 1e7))}M`;
  if (count >= 1e3) return `${(count / 1e3).toFixed(digitsFor(count, 1e4))}k`;
  return String(count);
}

// How many decimals a count shows: none from the count that is ten of its unit on.
function digitsFor(count, tenUnits) {
  if (count >= tenUnits) return 0;
  return 1;
}

export function percent(share) {
  return `${Math.round(share * 100)}%`;
}

// A length of time in words that fit a tile: 2h 10m, 4m 10s, 38s.
export function span(ms) {
  const seconds = Math.round(ms / 1000);
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${seconds % 60}s`;
  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}

// Every input token read: the new input, what the cache stored and what it served.
export function read(usage) {
  return usage.input + usage.cacheWrite + usage.cacheRead;
}

// Every token moved: all input read and all output written.
export function moved(usage) {
  return read(usage) + usage.output;
}

// The share of all input read that the cache served, or null before any input was read.
export function hitRate(usage) {
  const all = read(usage);
  if (all === 0) return null;
  return usage.cacheRead / all;
}

// A part of a whole as a share between 0 and 1, none of an empty whole.
export function shareOf(part, whole) {
  if (whole === 0) return 0;
  return part / whole;
}

export function shortModel(model) {
  return model.replace(/^claude-/, '');
}
