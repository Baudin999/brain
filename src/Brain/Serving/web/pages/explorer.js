// The Explorer: the knowledge base's main tool. The user searches the graph on a wide canvas, clicks a hit to read the
// node in full, and sees a map of it: its edges in on the left and out on the right, each with its relation, its weight
// and the day it was last travelled, and the day the node was last opened. Clicking a neighbour on the map selects it in
// turn.
//
// The search is the one ranking engine, over the scope the project focus names. Searching and looking are reading: the
// page never opens a node and never travels an edge, so no date or weight moves because the user looked. This slice only
// reads. Adding an edge, removing one, splitting a node and flagging it for review come next: the node's head and each
// edge row of the map are where their buttons go.
//
// The page renders with lit-html from explorerPage, its state: a handler changes it and renders again. The node is
// drawn by the one markdownView.
import { html, nothing } from '/lit-html.js';
import { app } from '/seam.js';
import { markdownView } from '/components/markdown.js';

const { state, call, toast, registerInbox, renderMain, focus } = app;

const EXPLORER = ':explorer';
const SEARCH_DELAY_MS = 160;

// query is what the user typed, hits the last search's answer and askedFocus the focus it was asked under. selected is
// the node in view by ref and explored the server's last answer for it. asked counts the searches and opened the node
// reads, so only the last of each shows.
const explorerPage = {
  query: '',
  hits: [],
  keywordsOnly: null,
  askedFocus: null,
  selected: null,
  explored: null,
  asked: 0,
  opened: 0,
};

let searchTimer = 0;
let readingOf = null;
let reading = null;

function redraw() {
  if (state.view === 'review' && state.inbox === EXPLORER) renderMain();
}

function onQuery(event) {
  explorerPage.query = event.target.value;
  clearTimeout(searchTimer);
  searchTimer = setTimeout(search, SEARCH_DELAY_MS);
}

async function search() {
  explorerPage.asked++;
  const asked = explorerPage.asked;
  const query = explorerPage.query.trim();
  explorerPage.askedFocus = focus();
  if (!query) {
    explorerPage.hits = [];
    explorerPage.keywordsOnly = null;
    redraw();
    return;
  }
  const scope = encodeURIComponent(focus() ?? '');
  const { ok, body } = await call(`/api/explore/search?q=${encodeURIComponent(query)}&focus=${scope}`);
  if (asked !== explorerPage.asked) return;
  if (!ok) {
    toast(body.error);
    return;
  }
  explorerPage.hits = body.hits;
  explorerPage.keywordsOnly = body.keywordsOnly;
  redraw();
}

// A change of focus changes the scopes searched, so the search is asked again under it.
function followFocus() {
  if (explorerPage.askedFocus === focus()) return;
  search();
}

async function select(reference) {
  explorerPage.selected = reference;
  explorerPage.opened++;
  const opened = explorerPage.opened;
  redraw();
  const { ok, body } = await call(`/api/explore?ref=${encodeURIComponent(reference)}`);
  if (opened !== explorerPage.opened) return;
  if (!ok) {
    toast(body.error);
    return;
  }
  explorerPage.explored = body;
  redraw();
}

// ---- The hits ----

// A snippet's matched words sit between \u0002 and \u0003; each is marked, the rest stays text.
function snippetView(snippet) {
  const parts = snippet.split('\u0002').map((part, index) => {
    if (index === 0) return part;
    const [found, ...rest] = part.split('\u0003');
    return html`<mark>${found}</mark>${rest.join('')}`;
  });
  return html`${parts}`;
}

function hitRow(hit) {
  const current = explorerPage.selected === hit.ref;
  return html`
    <li>
      <button class="row hit" aria-current=${String(current)} @click=${() => select(hit.ref)}>
        <span class="hit-title">${hit.title || hit.ref}</span>
        ${hit.snippet ? html`<span class="hit-snippet">${snippetView(hit.snippet)}</span>` : nothing}
        <span class="hit-ref">${hit.ref}${hit.kind === 'idea' ? ', an idea' : ''}, ${hit.tier}</span>
      </button>
    </li>`;
}

function hitsView() {
  if (!explorerPage.query.trim()) return html`<p class="explorer-note">Search by words, a name or a meaning.</p>`;
  if (!explorerPage.hits.length) return html`<p class="explorer-note">No node is sure or likely.</p>`;
  return html`
    <ol class="explorer-hits">${explorerPage.hits.map(hitRow)}</ol>
    ${explorerPage.keywordsOnly ? html`<p class="explorer-note">Keyword hits only: ${explorerPage.keywordsOnly}.</p>` : nothing}`;
}

function searchView() {
  const scope = focus() ?? 'every graph';
  return html`
    <section class="explorer-search" aria-label="Search">
      <input class="field search" type="search" placeholder="Search the graph" autocomplete="off" spellcheck="false" aria-label="Search the graph"
        .value=${explorerPage.query} @input=${onQuery}>
      <p class="explorer-note">Searching ${scope}</p>
      ${hitsView()}
    </section>`;
}

// ---- The node ----

function dayView(day, never) {
  if (!day) return never;
  return day;
}

function nodeView(explored) {
  const node = explored.node;
  if (readingOf !== explored) {
    readingOf = explored;
    reading = markdownView(node.body);
  }
  return html`
    <article class="explorer-node">
      <header class="explorer-node-head">
        <p class="doc-meta">
          <span>${node.ref}</span>
          ${node.kind ? html`<span>${node.kind}</span>` : nothing}
          ${node.subjects.map((subject) => html`<span class="subject">${subject}</span>`)}
        </p>
        <h1 class="doc-title">${node.title || node.slug}</h1>
        <p class="doc-meta">
          <span>Born ${dayView(node.born, 'unknown')}</span>
          <span>Last opened ${dayView(explored.lastOpened, 'never')}</span>
        </p>
      </header>
      ${reading}
      ${node.why ? html`<section class="doc-section"><h2>Why</h2><p>${node.why}</p></section>` : nothing}
    </article>`;
}

// ---- The map ----

const MAP_WEIGHT_FULL = 8;

function weightView(weight) {
  return html`<meter class="explorer-weight" min="0" max=${MAP_WEIGHT_FULL} value=${weight} title="weight ${weight.toFixed(2)}"></meter>`;
}

function edgeBody(edge) {
  return html`
    <span class="explorer-edge-rel">${edge.rel}</span>
    <span class="explorer-edge-title">${edge.title || edge.ref || edge.target}</span>
    ${weightView(edge.weight)}
    <span class="explorer-edge-facts">${edge.weight.toFixed(2)}, last travelled ${dayView(edge.lastTravelled, 'never')}</span>`;
}

function edgeRow(edge) {
  if (!edge.ref) return html`<li class="explorer-edge explorer-edge-dead">${edgeBody(edge)}</li>`;
  return html`<li><button class="row explorer-edge" @click=${() => select(edge.ref)}>${edgeBody(edge)}</button></li>`;
}

function edgeColumn(heading, edges) {
  return html`
    <section class="explorer-edges" aria-label=${heading}>
      <h2 class="explorer-edges-head">${heading}</h2>
      ${edges.length ? html`<ol>${edges.map(edgeRow)}</ol>` : html`<p class="explorer-note">None.</p>`}
    </section>`;
}

function mapView(explored) {
  const into = explored.edges.filter((edge) => edge.direction === 'in');
  const out = explored.edges.filter((edge) => edge.direction === 'out');
  return html`
    <aside class="explorer-map" aria-label="Map of edges">
      ${edgeColumn(`In, ${into.length}`, into)}
      <p class="explorer-centre">${explored.node.title || explored.node.slug}</p>
      ${edgeColumn(`Out, ${out.length}`, out)}
    </aside>`;
}

function explorerView() {
  const explored = explorerPage.explored;
  const shown = explored && explored.node.ref === explorerPage.selected;
  const read = shown ? nodeView(explored) : html`<div class="quiet"><h2>Explorer</h2><p>Click a hit to read the node and see its edges.</p></div>`;
  return html`
    <div class="explorer">
      ${searchView()}
      <div class="explorer-read">${read}</div>
      ${shown ? mapView(explored) : nothing}
    </div>`;
}

registerInbox({
  name: EXPLORER,
  label: 'Explorer',
  ownSide: true,
  bottom: true,
  // Reading the graph is not work that waits for the user.
  count: () => 0,
  layout: () => 'bench',
  drawn: followFocus,
  view: explorerView,
});
