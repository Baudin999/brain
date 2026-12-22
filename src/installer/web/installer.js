// brain's installer: one window with three sections, the build of brain and its plugins, the settings with every
// change on disk and its diff, and the guided Gmail setup.
//
// It is built as the workspace is. The installer's state lives on its server, and the window reads it whole from one
// query, /api/state, again each time the event stream says it changed. A command has a name, a title and a run; a key,
// a click and a field's Enter all end in executing one, and nothing changes the install another way: a command that
// changes the install is posted to /api/command, and the server runs it. The keymap is data: a key, a command and the
// arguments it takes from the state. A view draws from the state with lit-html and never changes it.
//
// The launch, the calls, the event stream and the theme go through the shared window.js.
'use strict';

const SESSION_KEY = 'installer.session';
const SECTIONS = ['build', 'settings', 'gmail'];

// The window's state: the installer's, as the last query returned it, and the window's own: the section the keys are
// in, the command the server refused last, and why the window shut.
const installer = {
  session: null,
  view: null,
  section: 'build',
  refused: null,
  shut: null,
};

const commands = new Map();

// Every command: the window's own, which move the keys, and the installer's, which the server runs.
function command(name, title, run) {
  commands.set(name, { name, title, run });
}

// A command the server runs: its arguments come from the key or the view that executes it.
function serverCommand(name, title) {
  command(name, title, (state, args) => post(name, args));
}

command('section', 'Go to a section', (state, args) => {
  state.section = args.section;
  document.getElementById(args.section)?.scrollIntoView({ block: 'start' });
});
serverCommand('build', 'Build brain and its plugins');
serverCommand('install', 'Continue: install brain');
serverCommand('choose', 'Make a choice');
serverCommand('gmail-add', 'Add a Gmail connection');
serverCommand('gmail-console', 'Open a step of the Google Cloud console');
serverCommand('gmail-client', 'Take the OAuth client');
serverCommand('gmail-login', 'Log a connection in');
serverCommand('gmail-fix', 'Open the page that fixes a connection');
serverCommand('gmail-done', 'Done: check the connection again');
serverCommand('gmail-check', 'Check a connection');

// The keymap: a key, the command it executes, the arguments it takes from the state, and when it applies. The fields
// take their own Enter.
const keymap = [
  { key: '1', command: 'section', args: () => ({ section: 'build' }) },
  { key: '2', command: 'section', args: () => ({ section: 'settings' }) },
  { key: '3', command: 'section', args: () => ({ section: 'gmail' }) },
  { key: 'b', command: 'build', args: () => ({}) },
  { key: 'a', command: 'choose', args: (state) => ({ field: 'aot', value: String(!state.view.build.aot) }) },
  { key: 'd', command: 'choose', args: (state) => ({ field: 'development', value: String(!chosen(state).development) }) },
  { key: 'm', command: 'choose', args: (state) => ({ field: 'mode', value: nextMode(state) }) },
  { key: 'r', command: 'choose', args: (state) => ({ field: firstAsk(state), value: 'false' }), when: (state) => firstAsk(state) !== null },
  { key: 'k', command: 'choose', args: (state) => ({ field: firstAsk(state), value: 'true' }), when: (state) => firstAsk(state) !== null },
  { key: 'Enter', command: 'install', args: () => ({}), when: (state) => canContinue(state) },
  { key: 'l', command: 'gmail-login', args: (state) => ({ name: current(state, 'login').name }), when: (state) => current(state, 'login') !== null },
  { key: 'o', command: 'gmail-fix', args: (state) => ({ name: current(state, 'api').name }), when: (state) => current(state, 'api') !== null },
  { key: 'Shift+D', command: 'gmail-done', args: (state) => ({ name: current(state, 'api').name }), when: (state) => current(state, 'api') !== null },
];

function chosen(state) {
  return state.view.settings.choices;
}

function nextMode(state) {
  const modes = state.view.settings.modes.map((each) => each.mode);
  const at = modes.indexOf(chosen(state).mode);
  return modes[(at + 1) % modes.length];
}

// The first replace or keep the user must still answer, or null.
function firstAsk(state) {
  const asks = chosen(state).asks;
  if (asks.length === 0) return null;
  return asks[0];
}

// The first connection whose step is step, or null.
function current(state, step) {
  return state.view.gmail.connections.find((connection) => connection.step === step) ?? null;
}

function busy(state) {
  return state.view.status === 'installing' || state.view.build.running;
}

function canContinue(state) {
  if (busy(state)) return false;
  if (state.view.settings.refusal) return false;
  return chosen(state).asks.length === 0;
}

// ---- Executing ----

async function execute(name, args = {}) {
  const found = commands.get(name);
  if (!found || !installer.view) return;
  installer.refused = null;
  try {
    await found.run(installer, args);
  } catch (error) {
    installer.refused = error.message;
  }
  draw();
}

async function post(name, args) {
  const { ok, body } = await windowCall('/api/command', { method: 'POST', body: JSON.stringify({ name, args }) });
  if (!ok) throw new Error(body?.error ?? `${name} was refused`);
}

async function refresh() {
  const { ok, body } = await windowCall('/api/state');
  if (!ok) return;
  installer.view = body;
  draw();
}

function keyName(event) {
  const parts = [];
  if (event.ctrlKey) parts.push('Ctrl');
  if (event.altKey) parts.push('Alt');
  if (event.metaKey) parts.push('Meta');
  let key = event.key;
  if (event.shiftKey && key.length === 1) key = key.toUpperCase();
  if (event.shiftKey) parts.push('Shift');
  parts.push(key);
  return parts.join('+');
}

function onKey(event) {
  if (!installer.view || installer.shut) return;
  const typing = event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement;
  if (typing) return;
  const key = keyName(event);
  const binding = keymap.find((each) => each.key === key && (!each.when || each.when(installer)));
  if (!binding) return;
  event.preventDefault();
  execute(binding.command, binding.args(installer));
}

// ---- Drawing ----

function draw() {
  render(page(installer), document.getElementById('app'));
}

function page(state) {
  if (state.shut) {
    return html`<div class="quiet"><h2>This window is closed</h2><p>${state.shut}</p></div>`;
  }
  if (!state.view) {
    return html`<div class="quiet"><h2>Install brain</h2><p>Opening the installer.</p></div>`;
  }
  const view = state.view;
  return html`
    <div class="installer">
      <header class="installer-head">
        <h1 class="installer-title">${view.publish ? 'Publish brain' : 'Install brain'}</h1>
        <nav class="segmented" aria-label="Sections">
          ${SECTIONS.map((section, at) => html`
            <button aria-pressed=${String(state.section === section)} @click=${() => execute('section', { section })}>
              <kbd>${at + 1}</kbd> ${sectionTitle(section)}</button>`)}
        </nav>
      </header>
      ${state.refused ? html`<p class="installer-problem" role="alert">${state.refused}</p>` : nothing}
      ${view.problem ? html`<p class="installer-problem" role="alert">${view.problem}</p>` : nothing}
      <main class="installer-main">
        ${aboutView(view)}
        ${buildView(view)}
        ${settingsView(view)}
        ${gmailView(view)}
        ${continueView(state)}
        ${logView(view)}
      </main>
    </div>`;
}

function sectionTitle(section) {
  if (section === 'build') return 'Build';
  if (section === 'settings') return 'Settings';
  return 'Gmail';
}

function aboutView(view) {
  return html`
    <section class="installer-about" aria-label="What brain is">
      ${view.about.map((paragraph) => html`<p>${paragraph}</p>`)}
      <p class="installer-muted">Installing from ${view.checkout}. Your choices are kept in ${view.choicesFile}${view.firstInstall ? ', from this install on' : ''}.</p>
    </section>`;
}

function buildView(view) {
  const build = view.build;
  return html`
    <section id="build" class="installer-section" aria-labelledby="build-title">
      <h2 id="build-title" class="installer-section-title">Build</h2>
      <div class="field-row">
        <div class="field-row-label">
          <span>Native AOT</span>
          <span class="field-row-hint">One native binary each, quick to start on every hook. Off builds JIT, in seconds rather than minutes.</span>
        </div>
        <div class="field-row-controls">
          <button class="toggle" role="switch" aria-checked=${String(build.aot)} aria-label="Native AOT" ?disabled=${build.running}
            @click=${() => execute('choose', { field: 'aot', value: String(!build.aot) })}><span class="toggle-knob"></span></button>
          <kbd>a</kbd>
        </div>
      </div>
      <ul class="installer-targets">
        ${build.targets.map((target) => html`
          <li class="installer-target" data-status=${target.status}>
            <div class="installer-target-head">
              <span class="installer-target-name">${target.name}</span>
              <span class="installer-muted">${target.project} into ${target.output}</span>
              <span class="chip">${target.status}${target.seconds !== null && target.seconds !== undefined ? html` · ${Math.round(target.seconds)} s` : nothing}</span>
            </div>
            ${target.tail.length > 0 ? html`<pre class="installer-tail">${target.tail.join('\n')}</pre>` : nothing}
          </li>`)}
      </ul>
      <button class="button" ?disabled=${busy(installer)} @click=${() => execute('build')}><kbd>b</kbd> Build now</button>
    </section>`;
}

function settingsView(view) {
  const settings = view.settings;
  const choices = settings.choices;
  return html`
    <section id="settings" class="installer-section" aria-labelledby="settings-title">
      <h2 id="settings-title" class="installer-section-title">Settings</h2>
      ${settings.refusal ? html`<pre class="installer-problem">${settings.refusal}</pre>` : nothing}
      <div class="field-row">
        <div class="field-row-label">
          <span>Install as</span>
          <span class="field-row-hint">A user links Claude Code to the harness brain carries. Development links the parts you pick to this checkout's harness, for brain's own development.</span>
        </div>
        <div class="field-row-controls">
          <div class="segmented" role="radiogroup" aria-label="Install as">
            <button role="radio" aria-checked=${String(!choices.development)} @click=${() => execute('choose', { field: 'development', value: 'false' })}>user</button>
            <button role="radio" aria-checked=${String(choices.development)} @click=${() => execute('choose', { field: 'development', value: 'true' })}>development</button>
          </div>
          <kbd>d</kbd>
        </div>
      </div>
      ${choices.development ? partsView(settings) : nothing}
      <div class="field-row">
        <div class="field-row-label">
          <span>Permission mode</span>
          <span class="field-row-hint">The mode Claude Code starts in, permissions.defaultMode in its settings.json. Auto is never a default: it is yours to pick.</span>
        </div>
        <div class="field-row-controls"><kbd>m</kbd></div>
      </div>
      <ul class="installer-modes">
        ${settings.modes.map((mode) => html`
          <li><button class="row" aria-current=${String(mode.mode === choices.mode)} @click=${() => execute('choose', { field: 'mode', value: mode.mode })}>
            <span class="installer-mode-name">${mode.mode}</span><span class="installer-muted">${mode.meaning}</span></button></li>`)}
      </ul>
      <div class="field-row">
        <div class="field-row-label">
          <span>Your personal files</span>
          <span class="field-row-hint">The data repo with your graph. Anywhere but the default, brain's settings.json sets BRAIN_HOME for Claude Code, and your shell needs it too.</span>
        </div>
        <div class="field-row-controls">
          <input class="field mono installer-input" aria-label="Your personal files" .value=${choices.data}
            @keydown=${(event) => { if (event.key === 'Enter') execute('choose', { field: 'data', value: event.target.value }); }}>
        </div>
      </div>
      ${changesView(settings)}
    </section>`;
}

function partsView(settings) {
  const picked = settings.choices.parts;
  const toggled = (part) => {
    if (picked.includes(part)) return picked.filter((each) => each !== part);
    return [...picked, part];
  };
  const value = (parts) => (parts.length === 0 ? 'none' : parts.join(','));
  return html`
    <div class="field-row">
      <div class="field-row-label">
        <span>Linked to this checkout</span>
        <span class="field-row-hint">The parts you pick link to this checkout's harness, and the rest to the installed harness.</span>
      </div>
      <div class="field-row-controls segmented">
        ${settings.parts.map((part) => html`
          <button aria-pressed=${String(picked.includes(part))} @click=${() => execute('choose', { field: 'parts', value: value(toggled(part)) })}>${part}</button>`)}
      </div>
    </div>`;
}

function changesView(settings) {
  const preview = settings.preview;
  if (!preview) return nothing;
  return html`
    <h3 class="installer-subtitle">Every change on your disk</h3>
    <p class="installer-muted">Each change with its diff. Nothing changes before you press continue.</p>
    <ul class="installer-changes">
      ${preview.changes.map((change) => html`
        <li class="installer-change">
          <p class="installer-change-head">${change.heading}</p>
          ${change.loss ? ownView(settings, change) : nothing}
          ${change.diff.length > 0 ? html`<details class="installer-diff"><summary class="fold">diff, ${change.diff.length} lines</summary><pre>${change.diff.map(diffLine)}</pre></details>` : nothing}
        </li>`)}
    </ul>
    ${preview.data ? html`<p class="installer-change-head">${preview.data}</p>` : nothing}
    ${preview.model.length > 0 ? html`<pre class="installer-tail">${preview.model.join('\n')}</pre>` : nothing}
    ${preview.inPlace.length > 0 ? html`<p class="installer-muted">Already in place: ${preview.inPlace.join(', ')}</p>` : nothing}
    ${preview.notes.map((note) => html`<p class="installer-muted">${note}</p>`)}`;
}

function diffLine(line) {
  let tone = 'same';
  if (line.startsWith('+') && !line.startsWith('+++')) tone = 'added';
  if (line.startsWith('-') && !line.startsWith('---')) tone = 'removed';
  return html`<span class="installer-diff-line" data-tone=${tone}>${line}\n</span>`;
}

// The clear choice on a CLAUDE.md or settings.json of the user's own: replace it, or keep it and lack what brain needs.
function ownView(settings, change) {
  const field = change.target.endsWith('CLAUDE.md') ? 'keepClaudeMd' : 'keepSettings';
  const keep = settings.choices[field];
  return html`
    <div class="installer-own" role="group" aria-label="Replace or keep">
      <p>${change.loss}</p>
      <div class="segmented" role="radiogroup" aria-label="Replace or keep">
        <button role="radio" aria-checked=${String(keep === false)} @click=${() => execute('choose', { field, value: 'false' })}><kbd>r</kbd> replace it</button>
        <button role="radio" aria-checked=${String(keep === true)} @click=${() => execute('choose', { field, value: 'true' })}><kbd>k</kbd> keep mine</button>
      </div>
    </div>`;
}

function gmailView(view) {
  const gmail = view.gmail;
  return html`
    <section id="gmail" class="installer-section" aria-labelledby="gmail-title">
      <h2 id="gmail-title" class="installer-section-title">Gmail</h2>
      <p class="installer-muted">A connection lets Claude read one Gmail account, read-only, through brain's own MCP server. Its local name, such as work, becomes the scheme gmail-work and the server brain-gmail-work. Its token stays in ${gmail.store}, readable by you only.</p>
      <ul class="installer-connections">
        ${gmail.connections.map((connection) => connectionView(gmail, connection))}
      </ul>
      <div class="field-row">
        <div class="field-row-label">
          <span>New connection</span>
          <span class="field-row-hint">A local name, lowercase and hyphens, then Enter.</span>
        </div>
        <div class="field-row-controls">
          <input class="field mono installer-input" aria-label="New connection" placeholder="work"
            @keydown=${(event) => { if (event.key === 'Enter') execute('gmail-add', { name: event.target.value.trim() }); }}>
        </div>
      </div>
    </section>`;
}

function connectionView(gmail, connection) {
  return html`
    <li class="installer-connection" data-health=${connection.health}>
      <div class="installer-target-head">
        <span class="installer-target-name">${connection.name}</span>
        <span class="installer-muted">${connection.address ?? 'no address yet'} · ${connection.scheme} · ${connection.server}</span>
        <span class="chip">${connection.health}${connection.registered ? ' · registered' : ''}</span>
      </div>
      <p>${connection.detail}</p>
      ${stepView(gmail, connection)}
    </li>`;
}

function stepView(gmail, connection) {
  const name = connection.name;
  if (connection.step === 'client') {
    return html`
      <ol class="installer-steps">
        ${gmail.console.map((step) => html`
          <li><button class="button" @click=${() => execute('gmail-console', { step: step.id })}>Open</button>
            <strong>${step.title}.</strong> ${step.click}</li>`)}
      </ol>
      <input class="field" type="file" aria-label="The client JSON Google downloaded" accept=".json,application/json"
        @change=${(event) => pickClient(name, event)}>`;
  }
  if (connection.step === 'login') {
    return html`<button class="button highlight" @click=${() => execute('gmail-login', { name })}><kbd>l</kbd> Log in with Google</button>`;
  }
  if (connection.step === 'api') {
    return html`
      <button class="button" @click=${() => execute('gmail-fix', { name })}><kbd>o</kbd> Open the page again</button>
      <button class="button highlight" @click=${() => execute('gmail-done', { name })}><kbd>D</kbd> Done</button>`;
  }
  if (connection.step === 'check') {
    return html`<button class="button" @click=${() => execute('gmail-check', { name })}>Check it</button>`;
  }
  return nothing;
}

// The file the user picked is read here and its text goes to the server, which takes the client from it.
async function pickClient(name, event) {
  const file = event.target.files?.[0];
  if (!file) return;
  execute('gmail-client', { name, json: await file.text() });
}

function continueView(state) {
  const view = state.view;
  const preview = view.settings.preview;
  return html`
    <section class="installer-section installer-continue" aria-label="Continue">
      ${preview ? html`<pre class="installer-summary">${preview.continue}</pre>` : nothing}
      ${chosen(state).asks.length > 0 ? html`<p class="installer-problem">Choose to replace or keep your own file above first.</p>` : nothing}
      <button class="button yes" ?disabled=${!canContinue(state)} @click=${() => execute('install')}><kbd>Enter</kbd> Continue: install brain</button>
      <span class="chip">${view.status}</span>
      <p class="installer-muted">brain uninstall puts everything back the way it was.</p>
    </section>`;
}

function logView(view) {
  if (view.log.length === 0) return nothing;
  return html`
    <section class="installer-section" aria-label="What the install did">
      <h3 class="installer-subtitle">What it did</h3>
      <pre class="installer-tail">${view.log.join('\n')}</pre>
    </section>`;
}

// ---- Starting ----

function heard(event) {
  if (event === 'changed') refresh();
  if (event === 'close') shut('A newer installer window took over.');
  if (event === 'theme') windowSwapTheme(draw);
}

function shut(why) {
  installer.shut = why;
  windowForget(SESSION_KEY);
  draw();
}

async function start() {
  draw();
  installer.session = await windowLaunch(SESSION_KEY);
  if (!installer.session) {
    shut('This window\'s launch is no longer valid. Run ./install.sh again.');
    return;
  }
  document.addEventListener('keydown', onKey);
  window.addEventListener('pagehide', windowBye);
  await refresh();
  windowListen(heard, (why) => shut(why === 'session' ? 'This window\'s session ended.' : 'The installer stopped.'), () => installer.shut !== null);
}

start();
