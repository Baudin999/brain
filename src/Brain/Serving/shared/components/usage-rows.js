// The per-agent rows of a stretch of usage: a row for each part of a whole, an agent of a session, the agents of one
// kind across sessions, a project of every session or a session of a project. Each row names its part and says what it
// is, draws its share of the tokens as a bar as long as its share of the largest row's, in the hue of its kind, and
// gives its own figures and models.
import { html, nothing } from '/lit-html.js';
import { hitRate, moved, percent, shareOf, shortModel, span, tokens } from '/usage.js';

// What a row says of the cache: its hit rate, or that it has not read any yet.
function cachedSaid(usage) {
  const rate = hitRate(usage);
  if (rate === null) return 'no cache yet';
  return `${percent(rate)} cached`;
}

function rowView(row, most, all) {
  const usage = row.usage;
  const share = moved(usage);
  const ofAll = percent(shareOf(share, all));
  const barWidth = shareOf(share, most) * 100;
  const turns = usage.turns === 1 ? 'turn' : 'turns';
  return html`
    <li class="usage-rows-row" data-kind=${row.kind}>
      <span class="usage-rows-name"><i class="usage-rows-dot"></i>${row.name}<span class="usage-rows-detail">${row.detail}</span></span>
      <svg class="usage-rows-share" viewBox="0 0 100 1" preserveAspectRatio="none" role="img" aria-label=${`${ofAll} of the tokens`}>
        <rect class="usage-rows-fill" x="0" y="0" width=${barWidth} height="1"></rect>
      </svg>
      <span class="usage-rows-figures">
        <b>${tokens(share)}</b>
        <span>${ofAll}</span>
        <span>${cachedSaid(usage)}</span>
        <span>${usage.turns} ${turns}, ${span(usage.turnMs)}</span>
        ${usage.compactions > 0 ? html`<span>${usage.compactions} compacted</span>` : nothing}
        <span class="usage-rows-model">${row.models.map(shortModel).join(', ')}</span>
      </span>
    </li>
  `;
}

// rows are { name, kind, detail, models, usage }, each a part of whole, the usage they make up together.
export function usageRowsView(rows, whole) {
  const all = moved(whole);
  const most = Math.max(0, ...rows.map((row) => moved(row.usage)));
  return html`<ul class="usage-rows">${rows.map((row) => rowView(row, most, all))}</ul>`;
}
