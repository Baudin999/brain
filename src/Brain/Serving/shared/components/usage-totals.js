// The totals of a stretch of usage: one session's, one project's, or every session's together. The one large figure is
// the cache hit rate, since what the cache serves is what keeps using brain cheap; beside it all input read with what
// was new, the output, the cache's writes and reads, the turns with how long they ran, and the compactions.
import { html, nothing } from '/lit-html.js';
import { hitRate, percent, read, span, tokens } from '/usage.js';

function tile(value, label, note) {
  return html`<div class="usage-totals-tile"><span class="usage-totals-value">${value}</span><span class="usage-totals-label">${label}</span>${note ? html`<span class="usage-totals-note">${note}</span>` : nothing}</div>`;
}

function hitTile(usage) {
  const rate = hitRate(usage);
  if (rate === null) return tile('none yet', 'Cache hit rate');
  return html`
    <div class="usage-totals-tile usage-totals-hit">
      <span class="usage-totals-value usage-totals-big">${percent(rate)}</span>
      <span class="usage-totals-label">Cache hit rate</span>
      <span class="usage-totals-note">${tokens(usage.cacheRead)} of ${tokens(read(usage))} input read from the cache</span>
    </div>
  `;
}

// usage is the server's figures of the stretch.
export function usageTotalsView(usage) {
  const turns = usage.turns === 1 ? 'Turn' : 'Turns';
  const compacted = usage.compactions === 1 ? 'Compaction' : 'Compactions';
  return html`
    <div class="usage-totals">
      ${hitTile(usage)}
      ${tile(tokens(read(usage)), 'Input', `${tokens(usage.input)} new`)}
      ${tile(tokens(usage.output), 'Output')}
      ${tile(tokens(usage.cacheWrite), 'Cache writes')}
      ${tile(tokens(usage.cacheRead), 'Cache reads')}
      ${tile(String(usage.turns), turns, span(usage.turnMs))}
      ${tile(String(usage.compactions), compacted)}
    </div>
  `;
}
