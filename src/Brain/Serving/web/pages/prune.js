// Prune keeps brain correct: one scope at a time, the nodes that need a look, read one by one with the reason an
// algorithm picked each, and talked over with the open agent beside it. The project focus picks the scope; on All the
// page asks for one, since a prune is never about everything.
//
// Four concerns share the page, each in its own place. The queue column lists the candidates, each with its algorithm
// as a chip. The main pane holds the candidate in full, its reason above its title, and the talk about it on its right,
// always open. Search is the window's reading pane: / opens it over the talk, a node opened from it reads beside the
// candidate as two documents, and Esc brings the talk back, then closes the node beside. The page knows the search only
// through openHit and the reading pane being open, so another search can take its place.
//
// The talk is the open agent and keeps what was said about each candidate, in brain serve's cache, so the user leaves a
// candidate and comes back to the same talk. The agent starts with the candidate, its reason and that earlier talk.
// Every write it stages waits for the user's yes in node review. The queue and where the user stopped stay too: brain
// serve keeps the queue each run made, and the window keeps the candidate in view per scope.
//
// A keep is the user's decision, committed in the scope by brain serve. Keep for now takes the candidate out until
// prune runs again for the scope; keep, don't nag, until the months the scope sets have passed. A keep waits until the
// candidate was in view long enough to be read, as an answer does.
//
// Keys: j and k step through the queue, f keeps for now, d keeps and doesn't nag, i or Alt+A moves into the talk, where
// Ctrl+Enter sends and Esc leaves it.
import { html, nothing } from '/lit-html.js';
import { app } from '/seam.js';
import { firstSitting } from '/state.js';

const { state, $, call, toast, keys, plainKey, registerInbox, renderMain, renderQueue, templateNode, ago, doc, focus, setFocus, toggleSide, phaseView, modelLabel, SETTLE_MS, FOLLOW_MS, BOTTOM_PX } = app;

const PRUNE = ':prune';
const AT_KEY = 'brain.prune.at.';
const INPUT = 'prune-input';
const FOR_NOW = 'for-now';
const DONT_NAG = 'dont-nag';
// A window changes nothing in its first two seconds, so a run asked in them, as on a window that opens on Prune, waits
// this long and asks again.
const ARMED_MS = 2500;

// scope is the scope the queue is of, null on All. queue is brain serve's view of it, null while it loads, and error
// why it could not. at is the slug in view and shownAt when it came into view. node is the candidate in full,
// { slug, view, drawn }, and beside a node read beside it from the search, { view, drawn }: each is drawn once, so a
// redraw while the agent streams leaves what the user reads and selects in place. talks holds each candidate's talk by
// slug: { view, draft, busy, following, atEnd, scrolled, drawn }, drawn holding each finished phase as it was drawn.
// busy holds each scope with a run or a keep in flight, so one scope never waits for another's. The focus can move
// while a call is in flight, so an answer is taken only while its scope is still the one in view.
const prune = {
  scope: null,
  queue: null,
  error: null,
  at: null,
  shownAt: 0,
  node: null,
  beside: null,
  talks: new Map(),
  busy: new Set(),
};

// ---- The queue ----

// The queue is read only while the page is in view: when it is shown, when the focus changes, and when a write lands,
// which may have given a candidate its why.
function loadIfShown() {
  if (state.inbox === PRUNE) loadScope();
}

// Reads the queue of the scope in focus; a scope prune never ran for runs at once, so its first look is its first run.
async function loadScope() {
  const scope = focus();
  if (prune.scope !== scope) {
    prune.scope = scope;
    prune.queue = null;
    prune.error = null;
    prune.at = null;
    prune.node = null;
    prune.beside = null;
    prune.talks = new Map();
  }
  if (scope === null) {
    redraw();
    return;
  }
  const { ok, body } = await call(`/api/prune?scope=${encodeURIComponent(scope)}`);
  if (prune.scope !== scope) return;
  if (!ok) {
    prune.error = body.error;
    redraw();
    return;
  }
  if (body.ran === null) {
    await run();
    return;
  }
  took(body);
}

// Runs prune again for the scope: every keep for now ends, and the queue is what the algorithms pick now.
async function run() {
  const scope = prune.scope;
  if (scope === null || busy()) return;
  prune.busy.add(scope);
  try {
    const answer = await askRun(scope);
    if (answer === null || prune.scope !== scope) return;
    const { ok, body } = answer;
    if (!ok) {
      prune.error = body.error;
      return;
    }
    if (body.notCommitted) toast(`The keeps are not committed: ${body.notCommitted}`);
    took(body);
  } finally {
    prune.busy.delete(scope);
    redraw();
  }
}

// Asks brain serve to run prune for the scope, and again while the window is still arming; null once the focus left the
// scope, since a run nobody looks at would end its keeps for now.
async function askRun(scope) {
  while (prune.scope === scope) {
    const answer = await call('/api/prune/run', { method: 'POST', body: JSON.stringify({ scope }) });
    if (answer.status !== 425) return answer;
    await new Promise((done) => setTimeout(done, ARMED_MS));
  }
  return null;
}

function busy() {
  return prune.busy.has(prune.scope);
}

// Takes the queue brain serve sent, and keeps the candidate in view: the one the user stopped on, while it waits, else
// the one now where it was, else the first.
function took(queue) {
  const before = candidates().findIndex((one) => one.slug === prune.at);
  prune.queue = queue;
  prune.error = null;
  const list = candidates();
  const stopped = storedAt();
  let next = list.find((one) => one.slug === prune.at) || list.find((one) => one.slug === stopped);
  if (!next && list.length) next = list[Math.min(Math.max(before, 0), list.length - 1)];
  const read = prune.node?.slug;
  show(next ? next.slug : null);
  // A candidate that stays in view is read again, since the graph may have changed under it.
  if (prune.at !== null && prune.at === read) loadNode(prune.at);
}

function candidates() {
  return prune.queue?.candidates || [];
}

function current() {
  return candidates().find((one) => one.slug === prune.at) || null;
}

// Puts a candidate in view: its node and its talk load, and the window remembers it as where the user stopped.
function show(slug) {
  if (prune.at !== slug) {
    prune.at = slug;
    prune.shownAt = performance.now();
    prune.beside = null;
  }
  rememberAt(slug);
  redraw();
  if (slug === null) return;
  if (prune.node?.slug !== slug) loadNode(slug);
  if (!prune.talks.has(slug)) loadTalk(slug);
}

function step(delta) {
  const list = candidates();
  if (!list.length) return;
  const at = list.findIndex((one) => one.slug === prune.at);
  show(list[Math.max(0, Math.min(list.length - 1, at + delta))].slug);
}

// Reads the candidate in full; the one already drawn stays in view until it comes.
async function loadNode(slug) {
  const scope = prune.scope;
  const one = candidates().find((candidate) => candidate.slug === slug);
  if (prune.node?.slug !== slug) prune.node = { slug, view: null, drawn: null };
  const { ok, body } = await call(`/api/node?ref=${encodeURIComponent(one.ref)}`);
  if (prune.scope !== scope || prune.node?.slug !== slug) return;
  const view = ok ? body : { error: body.error };
  prune.node = { slug, view, drawn: view.error ? null : doc(view) };
  redraw();
}

function storedAt() {
  try {
    return localStorage.getItem(AT_KEY + prune.scope);
  } catch {
    return null;
  }
}

function rememberAt(slug) {
  try {
    if (slug === null) localStorage.removeItem(AT_KEY + prune.scope);
    else localStorage.setItem(AT_KEY + prune.scope, slug);
  } catch {
    // A window without storage starts each scope at its first candidate.
  }
}

// ---- Keeps ----

async function keep(mode) {
  const one = current();
  if (!one || busy() || state.inbox !== PRUNE || state.view !== 'review') return;
  if (performance.now() - prune.shownAt < SETTLE_MS) {
    toast('This node just came into view. Read it, then keep it.');
    return;
  }
  const scope = prune.scope;
  prune.busy.add(scope);
  redraw();
  try {
    const { ok, body } = await call('/api/prune/keep', { method: 'POST', body: JSON.stringify({ scope, slug: one.slug, mode }) });
    if (!ok) {
      toast(body.error);
      return;
    }
    if (body.notCommitted) toast(`Kept, but not committed: ${body.notCommitted}`);
    else toast(mode === FOR_NOW ? `Kept ${title(one)} until prune runs again.` : `Kept ${title(one)}; it comes back in ${body.nagMonths} months.`);
    if (prune.scope === scope) took(body);
  } finally {
    prune.busy.delete(scope);
    redraw();
  }
}

// ---- The talk ----

function heldTalk(view) {
  return { view, draft: '', busy: false, following: false, atEnd: true, scrolled: 0, drawn: new Map() };
}

async function loadTalk(slug) {
  const scope = prune.scope;
  const { ok, body } = await call(`/api/prune/chat?scope=${encodeURIComponent(scope)}&slug=${encodeURIComponent(slug)}`);
  if (prune.scope !== scope || prune.talks.has(slug)) return;
  if (!ok) {
    toast(body.error);
    return;
  }
  const talk = heldTalk(body);
  prune.talks.set(slug, talk);
  redraw();
  follow(scope, talk);
}

async function send() {
  const talk = prune.talks.get(prune.at);
  if (!talk || talk.busy) return;
  if (talk.view.working) {
    toast('The agent is still answering.');
    return;
  }
  const text = talk.draft.trim();
  if (!text) {
    toast('Write something first.');
    return;
  }
  const scope = prune.scope;
  talk.busy = true;
  redraw();
  try {
    const { ok, body } = await call('/api/prune/say', { method: 'POST', body: JSON.stringify({ scope, slug: talk.view.slug, text }) });
    if (!ok) toast(body.error);
    else {
      talk.draft = '';
      talk.view = body;
      talk.atEnd = true;
    }
  } finally {
    talk.busy = false;
    redraw();
  }
  follow(scope, talk);
}

// Follows a talk while its agent answers, each ask waiting in brain serve until it changed past the version drawn,
// whether its candidate is in view or not.
async function follow(scope, talk) {
  if (talk.following) return;
  talk.following = true;
  try {
    while (prune.scope === scope && talk.view.working) {
      const asked = talk.view;
      const { ok, body } = await call(`/api/prune/chat?scope=${encodeURIComponent(scope)}&slug=${encodeURIComponent(asked.slug)}&since=${asked.version}`);
      if (prune.scope !== scope) return;
      if (!ok) {
        toast(body.error);
        return;
      }
      talk.view = body;
      redraw();
      await new Promise((done) => setTimeout(done, FOLLOW_MS));
    }
  } finally {
    talk.following = false;
  }
}

function onTalkScroll(talk, event) {
  const scroll = event.target;
  talk.scrolled = scroll.scrollTop;
  talk.atEnd = scroll.scrollHeight - scroll.scrollTop - scroll.clientHeight <= BOTTOM_PX;
}

function intoTalk() {
  $(INPUT)?.focus();
}

// ---- Search beside the candidate ----

// A node opened from the search reads beside the candidate, as two documents; the candidate stays in view.
async function openHit(ref) {
  const { scope, at: slug } = prune;
  if (slug === null) return;
  const { ok, body } = await call(`/api/node?ref=${encodeURIComponent(ref)}`);
  if (!ok) {
    toast(body.error);
    return;
  }
  if (prune.scope !== scope || prune.at !== slug) return;
  prune.beside = { view: body, drawn: doc(body, { ref: false }) };
  redraw();
}

function searching() {
  return !$('app').classList.contains('no-side');
}

// ---- Drawing ----

function redraw() {
  if (state.inbox !== PRUNE) return;
  renderQueue();
  if (state.view === 'review') renderMain();
}

function title(one) {
  return one.title || one.ref;
}

function pruneList() {
  if (prune.scope === null) return templateNode(html`<p class="queue-empty">Prune looks at one scope at a time. Pick one.</p>`);
  const list = candidates();
  const head = html`
    <div class="pane-head compact flush queue-head">
      <h1 class="pane-title">Prune ${prune.scope}</h1>
      <span class="queue-count">${prune.queue ? String(list.length) : ''}</span>
    </div>`;
  if (prune.error) return templateNode(html`${head}<p class="queue-empty queue-failing">${prune.error}</p>`);
  if (!prune.queue) return templateNode(html`${head}<p class="queue-empty">Finding what needs a look.</p>`);
  const shown = current();
  return templateNode(html`
    ${head}
    <p class="queue-empty prune-ran">
      Ran ${ago(prune.queue.ran)}
      <button class="link subtle" ?disabled=${busy()} title="Run prune again: every keep for now ends, and the queue is what needs a look now" @click=${run}>Run again</button>
    </p>
    ${list.length
      ? html`
        <ol>
          ${list.map((one) => html`
            <li class="queue-row">
              <button class="row queue-item" aria-current=${String(state.view === 'review' && one === shown)} @click=${() => show(one.slug)}>
                <span class="queue-title">${title(one)}</span>
                <span class="queue-sub">${one.kind || 'no kind'}</span>
              </button>
              <span class="chips"><span class="chip">${one.algorithm}</span></span>
            </li>`)}
        </ol>`
      : html`<p class="queue-empty">Nothing in ${prune.scope} needs a look now.</p>`}
    ${keptLine()}`);
}

function keptLine() {
  const { keptForNow, notNagged } = prune.queue;
  if (!keptForNow && !notNagged) return nothing;
  return html`<p class="queue-empty">Kept: ${keptForNow} for now, ${notNagged} not nagged.</p>`;
}

function pruneView() {
  if (prune.scope === null) return pickScope();
  if (prune.error) return html`<div class="quiet"><h2>Prune cannot read ${prune.scope}</h2><p>${prune.error}</p></div>`;
  if (!prune.queue) return html`<div class="quiet"><h2>Finding what needs a look in ${prune.scope}</h2></div>`;
  const one = current();
  if (!one) {
    return html`
      <div class="quiet">
        <h2>Nothing to prune in ${prune.scope}</h2>
        <p>No node of ${prune.scope} needs a look now, or you kept every one. Run again takes back every keep for now.</p>
      </div>`;
  }
  return html`
    <div class="prune">
      <div class="prune-read">${candidateView(one)}</div>
      <section class="prune-talk" aria-label="Talk about this node">${talkView(one)}</section>
    </div>`;
}

// On All, the page asks for one scope: personal, global or a project.
function pickScope() {
  return html`
    <div class="quiet">
      <h2>Prune one scope</h2>
      <p>A prune checks one scope against its own truth: a project against its code, personal against you, global against the world.</p>
      <p class="prune-scopes">
        ${state.projects.map((graph) => html`<button class="button" @click=${() => setFocus(graph.name)}>${graph.name}</button>`)}
      </p>
      <p class="keys">Focus on a project ${keys('Alt', 'P')}</p>
    </div>`;
}

function candidateView(one) {
  const node = prune.node?.slug === one.slug ? prune.node.view : null;
  let body = html`<p class="queue-empty">Reading ${one.ref}.</p>`;
  if (node?.error) body = html`<p>${node.error}</p>`;
  else if (node) body = prune.node.drawn;
  const wide = Boolean(prune.beside);
  return html`
    <div class=${wide ? 'page page-wide' : 'page'}>
      <p class="prune-reason"><span class="chip">${one.algorithm}</span><span>${one.reason}</span></p>
      ${wide ? besideView(body) : body}
      ${keepBar(one)}
    </div>`;
}

function besideView(body) {
  return html`
    <div class="beside">
      <div class="beside-write">${body}</div>
      <div class="beside-entry">
        <div class="card-head">
          <span class="card-ref">Read beside it: ${prune.beside.view.ref}</span>
          <button class="button" title="Close the node beside, Esc" @click=${closeBeside}>Close</button>
        </div>
        ${prune.beside.drawn}
      </div>
    </div>`;
}

function closeBeside() {
  prune.beside = null;
  redraw();
}

function keepBar(one) {
  const list = candidates();
  const months = prune.queue.nagMonths;
  return html`
    <div class="answer">
      <div class="answer-bar">
        <button class="button" ?disabled=${busy()} title="Out of the queue until prune runs again for ${prune.scope}" @click=${() => keep(FOR_NOW)}>Keep for now<kbd>F</kbd></button>
        <button class="button" ?disabled=${busy()} title="Out of the queue for ${months} months" @click=${() => keep(DONT_NAG)}>Keep, don't nag for ${months} months<kbd>D</kbd></button>
        <span class="spacer"></span>
        ${list.length > 1 ? html`<span class="answer-note">${list.indexOf(one) + 1} of ${list.length}</span>` : nothing}
      </div>
    </div>`;
}

function talkView(one) {
  const talk = prune.talks.get(one.slug);
  const sitting = firstSitting(true);
  const head = html`
    <header class="pane-head compact">
      <h2 class="pane-title">Talk it over</h2>
      ${sitting ? html`<span>${modelLabel(sitting.model)}, ${sitting.effort} effort</span>` : nothing}
    </header>`;
  if (!talk) return html`${head}<div class="chat-scroll"><p class="pane-empty">Reading what was said about it.</p></div>`;
  const view = talk.view;
  return html`
    ${head}
    <div class="chat-scroll" @scroll=${(event) => onTalkScroll(talk, event)}>
      ${view.phases.length
        ? view.phases.map((phase, index) => phaseDrawn(talk, phase, view.working && index === view.phases.length - 1))
        : html`<p class="pane-empty">Ask the agent whether this node still holds, or have it fix it: every write waits for your yes in node review. What you say here is kept with this node.</p>`}
      ${view.problem ? html`<p class="talk-problem" role="alert">${view.problem}</p>` : nothing}
    </div>
    <div class="talk-input">
      <textarea id=${INPUT} class="field writing" placeholder="Write to the agent" aria-label="Write to the agent" .value=${talk.draft} @input=${(event) => {
        talk.draft = event.target.value;
      }}></textarea>
      <div class="talk-input-foot">
        <span>Send ${keys('Ctrl', 'Enter')}</span>
        <span>Leave ${keys('Esc')}</span>
        <button class="button send" ?disabled=${talk.busy || view.working} @click=${send}>Send</button>
      </div>
    </div>`;
}

// A phase as the talk draws it: the one the agent still writes anew each time, every finished one once.
function phaseDrawn(talk, phase, live) {
  if (live) return phaseView(phase, talk.view);
  const key = `${phase.number}:${phase.who}`;
  if (!talk.drawn.has(key)) talk.drawn.set(key, phaseView(phase, null));
  return talk.drawn.get(key);
}

// After each draw the talk keeps where the user scrolled it, and follows the answer down while they read at its end.
function drawn() {
  const talk = prune.talks.get(prune.at);
  const scroll = $('main').querySelector('.prune-talk .chat-scroll');
  if (!talk || !scroll) return;
  scroll.scrollTop = talk.atEnd ? scroll.scrollHeight : talk.scrolled;
}

// ---- Keys and commands ----

function pruneKeys(event) {
  if (state.inbox !== PRUNE || state.view !== 'review') return false;
  const ctrl = event.ctrlKey || event.metaKey;
  if (event.target.id === INPUT) return talkKeys(event, ctrl);
  if (event.altKey && !ctrl && event.code === 'KeyA') {
    event.preventDefault();
    intoTalk();
    return true;
  }
  if (event.key === 'Escape') return escape(event);
  if (!plainKey(event)) return false;
  const actions = { j: () => step(1), k: () => step(-1), f: () => keep(FOR_NOW), d: () => keep(DONT_NAG), i: intoTalk };
  const action = actions[event.key.toLowerCase()];
  if (!action) return false;
  event.preventDefault();
  action();
  return true;
}

function talkKeys(event, ctrl) {
  if (event.key === 'Escape') {
    event.preventDefault();
    $('main').focus();
    return true;
  }
  if (ctrl && event.key === 'Enter') {
    event.preventDefault();
    send();
    return true;
  }
  return false;
}

// Esc brings the talk back from the search, then closes the node read beside the candidate.
function escape(event) {
  if (searching()) {
    event.preventDefault();
    toggleSide();
    $('main').focus();
    return true;
  }
  if (prune.beside) {
    event.preventDefault();
    closeBeside();
    return true;
  }
  return false;
}

function pruneCommands() {
  if (state.inbox !== PRUNE || prune.scope === null) return [];
  const one = state.view === 'review' ? current() : null;
  const several = candidates().length > 1;
  return [
    one && { name: 'Keep for now', keys: ['F'], run: () => keep(FOR_NOW) },
    one && { name: 'Keep, and don\u2019t nag', keys: ['D'], run: () => keep(DONT_NAG) },
    one && { name: 'Write to the agent', keys: ['I'], run: intoTalk },
    several && { name: 'Next candidate', keys: ['J'], run: () => step(1) },
    several && { name: 'Previous candidate', keys: ['K'], run: () => step(-1) },
    { name: `Run prune again for ${prune.scope}`, keys: [], run },
    ...candidates().map((candidate) => ({ name: title(candidate), group: candidate.algorithm, keys: [], run: () => show(candidate.slug) })),
  ].filter(Boolean);
}

registerInbox({
  name: PRUNE,
  label: 'Prune',
  ownSide: true,
  noWaiting: true,
  noChat: 'Prune holds its own talk beside each node',
  // A candidate is a look the user may take when he wants, not work that waits for him.
  count: () => 0,
  start: loadIfShown,
  shown: loadScope,
  focused: loadIfShown,
  changed: loadIfShown,
  list: pruneList,
  view: pruneView,
  drawn,
  openHit,
  keys: pruneKeys,
  commands: pruneCommands,
});
