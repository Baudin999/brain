// The installer: brain maintenance's tab that starts the standalone installer, the program ./install.sh starts from the
// checkout this brain was published from. It stays a program of its own, with its own window, since a first install
// has no brain yet and its install restarts brain serve, which moves this window onto the new build in place. A brain a
// package put on the machine has no checkout, and the page says so in place of the button.
//
// The page renders with lit-html from installerPage, its state: a handler changes it and renders again. Where the
// installer runs from is read once the window has its session.
import { html, nothing } from '/lit-html.js';
import { app } from '/seam.js';

const { state, call, toast, registerInbox, renderMain, templateNode } = app;

const INSTALLER = ':installer';

// view is brain serve's last answer, { checkout, log }, null until it came; busy holds while a start is in flight, and
// started once the installer started from this window.
const installerPage = {
  view: null,
  busy: false,
  started: false,
};

async function loadInstaller() {
  const { ok, body } = await call('/api/installer');
  if (!ok) {
    toast(body.error);
    return;
  }
  installerPage.view = body;
  redraw();
}

function redraw() {
  if (state.view === 'review' && state.inbox === INSTALLER) renderMain();
}

async function startInstaller() {
  if (installerPage.busy) return;
  installerPage.busy = true;
  redraw();
  try {
    const { ok, body } = await call('/api/installer', { method: 'POST' });
    if (!ok) {
      toast(body.error);
      return;
    }
    installerPage.view = body;
    installerPage.started = true;
    toast('The installer builds and opens its own window.');
  } finally {
    installerPage.busy = false;
    redraw();
  }
}

function installerList() {
  return templateNode(html`<p class="queue-empty">The installer builds brain and its plugins, and shows every change before it makes it.</p>`);
}

function startedView(view) {
  if (!installerPage.started) return nothing;
  return html`<p class="doc-meta">Started. It builds first, then opens its window; what it prints goes to ${view.log}.</p>`;
}

function installerView() {
  const view = installerPage.view;
  if (!view) return html`<div class="quiet"><h2>Installer</h2><p>Reading where the installer runs from.</p></div>`;
  if (view.checkout === null) {
    return html`
      <div class="quiet">
        <h2>Installer</h2>
        <p>The installer runs from a checkout of brain, and this brain was not published from one. A package installs and updates it.</p>
      </div>`;
  }
  return html`
    <div class="page">
      <p class="doc-meta">${view.checkout}</p>
      <h1 class="doc-title">Installer</h1>
      <p>Starts the installer as ./install.sh does from this checkout: it builds brain and every plugin, shows every choice and every change with its diff before it makes it, and sets up the Gmail connections. Once it installed, brain serve restarts on the new build, and this window moves onto it.</p>
      <button class="button" ?disabled=${installerPage.busy} @click=${startInstaller}>Start the installer</button>
      ${startedView(view)}
    </div>`;
}

registerInbox({
  name: INSTALLER,
  label: 'Installer',
  maintenance: true,
  noWaiting: true,
  // The installer is a program to start, not work that waits for the user.
  count: () => 0,
  start: loadInstaller,
  list: installerList,
  view: installerView,
});
