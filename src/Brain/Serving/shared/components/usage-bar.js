// The composition bar of a stretch of usage: one bar of how its tokens split into what the cache served, what it
// stored, what was new input and what the agents wrote, each part as wide as its share, with a legend that names each
// part and its count. A stretch that moved no token draws nothing.
import { html, nothing, svg } from '/lit-html.js';
import { moved, tokens } from '/usage.js';

// The parts of the tokens agents read and wrote, in the order the bar lays them down.
const PARTS = [
  { id: 'cacheRead', label: 'Served by the cache' },
  { id: 'cacheWrite', label: 'Stored in the cache' },
  { id: 'input', label: 'New input' },
  { id: 'output', label: 'Written' },
];

// usage is the server's figures of the stretch.
export function usageBarView(usage) {
  const all = moved(usage);
  if (all === 0) return nothing;
  let at = 0;
  const segments = [];
  for (const part of PARTS) {
    segments.push(svg`<rect class="usage-bar-part" data-part=${part.id} x=${at} y="0" width=${usage[part.id]} height="1"><title>${part.label}: ${tokens(usage[part.id])}</title></rect>`);
    at += usage[part.id];
  }
  const legend = PARTS.map((part) => html`<li data-part=${part.id}><i class="usage-bar-swatch"></i>${part.label} <b>${tokens(usage[part.id])}</b></li>`);
  return html`
    <div class="usage-bar">
      <svg class="usage-bar-track" viewBox=${`0 0 ${all} 1`} preserveAspectRatio="none" role="img" aria-label="How the tokens split">${segments}</svg>
      <ul class="usage-bar-legend">${legend}</ul>
    </div>
  `;
}
