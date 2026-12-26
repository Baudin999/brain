// A search hit's three lines, the one way both the reading pane and the Explorer draw it: its title, its snippet with the
// matched words marked, and its ref with the tier. The caller makes the row that holds them and says what a press does.
// A snippet's matched words sit between \u0002 and \u0003; each is marked and the rest stays text.
import { html, nothing } from '/lit-html.js';

export function searchHit(hit) {
  const idea = hit.kind === 'idea' ? ', an idea' : '';
  return html`
    <span class="hit-title">${hit.title || hit.ref}</span>
    ${hit.snippet ? html`<span class="hit-snippet">${snippetView(hit.snippet)}</span>` : nothing}
    <span class="hit-ref">${hit.ref}${idea}, ${hit.tier}</span>`;
}

function snippetView(snippet) {
  const parts = snippet.split('\u0002').map((part, index) => {
    if (index === 0) return part;
    const [found, ...rest] = part.split('\u0003');
    return html`<mark>${found}</mark>${rest.join('')}`;
  });
  return html`${parts}`;
}
