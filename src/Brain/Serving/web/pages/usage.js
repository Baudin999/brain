// Usage: what brain costs, summed from the record of every session that the data repo keeps in usage/. It has two
// levels. Me and my AI is every session of the user on this machine, every project together; a project is the sessions
// that ran in one folder, and opening it lists its sessions with their totals. A session's own level, its agents apart,
// is brain code's. The account is a filter over every level, not a level of its own: all of them, or one Anthropic
// login, the one Claude Code runs on now named by its email and every other by the start of its id. Each level is drawn
// with the usage components of the shared stylebook, the ones brain code's statistics panel draws: the totals, the
// composition bar and the per-agent rows. No money is shown.
//
// The page renders with lit-html from usagePage, its state: a handler changes it and renders again. The overview is
// read each time the tab is shown, never before, and the server brings the record up to date with the transcripts
// first.
import { html, nothing } from '/lit-html.js';
import { app } from '/seam.js';
import { usageBarView } from '/components/usage-bar.js';
import { usageRowsView } from '/components/usage-rows.js';
import { usageTotalsView } from '/components/usage-totals.js';
import { tokens, moved } from '/usage.js';

const { state, call, toast, registerInbox, showInbox, showReview, renderQueue, renderMain, templateNode } = app;

const USAGE = ':usage';
const ME = 'Me and my AI';
const STARTED = { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' };

// overview is the server's last answer, null until it came. account is the login shown by its id, null for all of them,
// and project the project open by its path, null for me and my AI. asked counts the reads, so only the last one shows.
const usagePage = {
  overview: null,
  account: null,
  project: null,
  asked: 0,
};

async function loadUsage() {
  usagePage.asked++;
  const asked = usagePage.asked;
  let query = '';
  if (usagePage.account !== null) query = `?account=${encodeURIComponent(usagePage.account)}`;
  const { ok, body } = await call(`/api/usage${query}`);
  if (asked !== usagePage.asked) return;
  if (!ok) {
    toast(body.error);
    return;
  }
  usagePage.overview = body;
  redraw();
}

function redraw() {
  renderQueue();
  if (state.view === 'review' && state.inbox === USAGE) renderMain();
}

// The project open, while the account shown still has a session in it.
function openProject() {
  const overview = usagePage.overview;
  if (!overview || usagePage.project === null) return null;
  return overview.projects.find((project) => project.path === usagePage.project) || null;
}

function openLevel(path) {
  usagePage.project = path;
  if (state.inbox !== USAGE) {
    showInbox(USAGE);
    return;
  }
  showReview();
}

function showAccount(id) {
  usagePage.account = id;
  loadUsage();
}

function sessionsSaid(count) {
  if (count === 1) return '1 session';
  return `${count} sessions`;
}

function levelSub(sum) {
  return `${tokens(moved(sum.usage))} tokens, ${sessionsSaid(sum.sessions)}`;
}

// The models a level's agents ran on, each once.
function modelsOf(sum) {
  return [...new Set(sum.kinds.flatMap((kind) => kind.models))];
}

// ---- The queue column ----

function accountsView(overview) {
  const choices = [{ id: null, name: 'All accounts' }, ...overview.accounts];
  const buttons = choices.map((one) => html`<button aria-pressed=${String(usagePage.account === one.id)} @click=${() => showAccount(one.id)}>${one.name}</button>`);
  return html`<div class="segmented usage-filter" role="group" aria-label="Account">${buttons}</div>`;
}

// The path of the level in view: the project open, or null for me and my AI.
function levelInView() {
  const project = openProject();
  if (project === null) return null;
  return project.path;
}

function levelRow(path, name, sub) {
  const current = state.view === 'review' && levelInView() === path;
  return html`
    <li class="queue-row">
      <button class="row queue-item" aria-current=${String(current)} @click=${() => openLevel(path)}>
        <span class="queue-title">${name}</span>
        <span class="queue-sub">${sub}</span>
      </button>
    </li>`;
}

function usageList() {
  const overview = usagePage.overview;
  if (!overview) return templateNode(html`<p class="queue-empty">Reading the record of your sessions.</p>`);
  return templateNode(html`
    ${accountsView(overview)}
    <ol>
      ${levelRow(null, ME, levelSub(overview.total))}
      ${overview.projects.map((project) => levelRow(project.path, project.name, levelSub(project.total)))}
    </ol>`);
}

// ---- The main pane ----

function accountSaid(overview) {
  const shown = overview.accounts.find((one) => one.id === overview.account);
  if (!shown) return 'every account';
  return shown.name;
}

// A level's totals, how its tokens split and its agents by kind; a level without a session says so.
function levelBody(sum) {
  if (sum.sessions === 0) return html`<p class="doc-meta">No session of this account is in the record yet.</p>`;
  return html`
    <div class="usage-level">
      ${usageTotalsView(sum.usage)}
      ${usageBarView(sum.usage)}
    </div>
    <section class="doc-section">
      <h2>By kind of agent</h2>
      ${usageRowsView(sum.kinds, sum.usage)}
    </section>`;
}

function meView(overview) {
  const total = overview.total;
  const rows = overview.projects.map((project) => ({ name: project.name, kind: 'project', detail: sessionsSaid(project.total.sessions), models: modelsOf(project.total), usage: project.total.usage }));
  return html`
    <div class="page">
      <p class="doc-meta">${accountSaid(overview)}, ${sessionsSaid(total.sessions)} in ${overview.projects.length} projects</p>
      <h1 class="doc-title">${ME}</h1>
      ${levelBody(total)}
      ${rows.length ? html`<section class="doc-section"><h2>By project</h2>${usageRowsView(rows, total.usage)}</section>` : nothing}
    </div>`;
}

function projectView(overview, project) {
  const rows = project.sessions.map((session) => ({
    name: new Date(session.started).toLocaleString(undefined, STARTED),
    kind: 'session',
    detail: `${session.account}, ${session.id.slice(0, 8)}`,
    models: session.models,
    usage: session.usage,
  }));
  return html`
    <div class="page">
      <p class="doc-meta">${accountSaid(overview)}, ${project.path}</p>
      <h1 class="doc-title">${project.name}</h1>
      ${levelBody(project.total)}
      <section class="doc-section">
        <h2>Sessions</h2>
        ${usageRowsView(rows, project.total.usage)}
      </section>
    </div>`;
}

function usageView() {
  const overview = usagePage.overview;
  if (!overview) {
    return html`
      <div class="quiet">
        <h2>${ME}</h2>
        <p>Reading the record of your sessions. The first read goes through every transcript Claude Code keeps, so it takes a while.</p>
      </div>`;
  }
  const project = openProject();
  if (project) return projectView(overview, project);
  return meView(overview);
}

registerInbox({
  name: USAGE,
  label: 'Usage',
  ownSide: true,
  bottom: true,
  maintenance: true,
  // What brain costs is a record to read, not work that waits for the user.
  count: () => 0,
  // The record is read when the tab is shown, never before: its first read goes through every transcript.
  start: () => {
    if (state.inbox === USAGE) loadUsage();
  },
  shown: loadUsage,
  list: usageList,
  view: usageView,
});
