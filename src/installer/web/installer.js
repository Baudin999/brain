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
// in, the command the server refused last with its arguments and why, shown beside the control that ran it, the
// connection whose removal waits on the user's confirm, and why the window shut.
const installer = {
  session: null,
  view: null,
  section: 'build',
  refused: null,
  removing: null,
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
serverCommand('gmail-account', 'Say which Google account and Cloud project a connection is for');
serverCommand('gmail-console', 'Open a page of the Google Cloud console as the connection\'s account');
serverCommand('gmail-client', 'Take the OAuth client from its JSON');
serverCommand('gmail-client-id', 'Take the OAuth client from its ID and secret');
serverCommand('gmail-login', 'Log a connection in');
serverCommand('gmail-cancel', 'Cancel a login that waits on Google');
serverCommand('gmail-fix', 'Open the page that fixes a connection');
serverCommand('gmail-done', 'Done: check the connection again');
serverCommand('gmail-check', 'Check a connection');
serverCommand('gmail-remove', 'Remove a connection: its registrations, its client and token, and its entry in install.json');

// A connection the server says asks first is removed only once the user confirmed it; any other goes at once.
command('gmail-ask-remove', 'Remove a connection, asking first when the installer says so', (state, args) => {
  const connection = state.view.gmail.connections.find((each) => each.name === args.name);
  if (connection?.asksFirst) {
    state.removing = args.name;
    return;
  }
  return post('gmail-remove', { name: args.name });
});
command('gmail-remove-confirmed', 'Remove the connection the user confirmed', (state, args) => {
  state.removing = null;
  return post('gmail-remove', { name: args.name, sure: 'true' });
});
command('gmail-keep', 'Keep the connection after all', (state) => {
  state.removing = null;
});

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
  { key: 'Enter', command: 'install', args: () => ({}), when: (state) => !busy(state) && state.view.status !== 'installed' },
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

// ---- Executing ----

async function execute(name, args = {}) {
  const found = commands.get(name);
  if (!found || !installer.view) return;
  installer.refused = null;
  try {
    await found.run(installer, args);
  } catch (error) {
    installer.refused = { name, args, message: error.message };
  }
  draw();
  if (installer.refused?.name === 'install') showAsk();
}

// A refused continue waits on an answer: the first replace or keep the user must still give is brought into view.
function showAsk() {
  document.querySelector('.installer-own')?.scrollIntoView({ block: 'center' });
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

// True when the key belongs to the element it was typed in: text typed in a field, or Enter and space on a button,
// which press it. Enter on a summary, a select or a link does what that element does, and never starts the install.
// A file field takes no typing, so the keys go on to the keymap.
function ownKey(event) {
  const target = event.target;
  // closest(), because the keyboard target of a summary is the summary itself but a link may wrap other elements.
  const ownsEnter = target instanceof Element && target.closest('summary, select, a[href]') !== null;
  if (event.key === 'Enter' && ownsEnter) return true;
  if (target instanceof HTMLTextAreaElement) return true;
  if (target instanceof HTMLInputElement) return target.type !== 'file';
  if (target instanceof HTMLButtonElement) return event.key === 'Enter' || event.key === ' ';
  return false;
}

function onKey(event) {
  if (!installer.view || installer.shut) return;
  if (ownKey(event)) return;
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
      ${state.refused && !placed(state.refused) ? html`<p class="installer-problem" role="alert">${state.refused.message}</p>` : nothing}
      ${view.problem && view.status !== 'failed' ? html`<p class="installer-problem" role="alert">${view.problem}</p>` : nothing}
      <main class="installer-main">
        ${aboutView(view)}
        ${buildView(view)}
        ${settingsView(view)}
        ${gmailView(state)}
        ${continueView(state)}
        ${logView(view)}
      </main>
    </div>`;
}

// True when the refused command has a place of its own to say why: the continue, and each Gmail connection or the
// form that adds one.
function placed(refused) {
  return refused.name === 'install' || refused.name.startsWith('gmail-');
}

// Why the server refused the command, beside the control that ran it, when it says the refusal is that control's.
function refusedHere(state, is) {
  const refused = state.refused;
  if (!refused || !is(refused)) return nothing;
  return html`<p class="installer-problem" role="alert">${refused.message}</p>`;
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
      <p class="installer-muted">Installing from ${view.checkout}. Each choice is kept in ${view.choicesFile} the moment you make it.</p>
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
            @change=${(event) => execute('choose', { field: 'data', value: event.target.value })}>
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
          ${change.loss ? ownView(settings.own.find((own) => own.target === change.target), change) : nothing}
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
function ownView(own, change) {
  if (!own) return nothing;
  const field = own.field;
  const keep = own.kept;
  return html`
    <div class="installer-own" role="group" aria-label="Replace or keep">
      <p>${change.loss}</p>
      <div class="segmented" role="radiogroup" aria-label="Replace or keep">
        <button role="radio" aria-checked=${String(keep === false)} @click=${() => execute('choose', { field, value: 'false' })}><kbd>r</kbd> replace it</button>
        <button role="radio" aria-checked=${String(keep === true)} @click=${() => execute('choose', { field, value: 'true' })}><kbd>k</kbd> keep mine</button>
      </div>
    </div>`;
}

function gmailView(state) {
  const gmail = state.view.gmail;
  return html`
    <section id="gmail" class="installer-section" aria-labelledby="gmail-title">
      <h2 id="gmail-title" class="installer-section-title">Gmail</h2>
      <p class="installer-muted">Optional: brain works without Gmail. Run ./install.sh again to connect an account later.</p>
      <p class="installer-muted">A connection lets Claude read one Gmail account, read-only, through brain's own MCP server. Its local name, such as work, becomes the scheme gmail-work and the server brain-gmail-work. Its OAuth client and token stay in ${gmail.store}, readable by you only.</p>
      ${formerView(gmail)}
      <ul class="installer-connections">
        ${gmail.connections.map((connection) => connectionView(state, connection))}
      </ul>
      ${addView(state)}
    </section>`;
}

// What the directory that held the accounts before still holds: what the install moves, and what it leaves.
function formerView(gmail) {
  const { directory, moving, clashing, others } = gmail.former;
  return html`
    ${moving.length > 0 ? html`<p>Continue moves ${moving.join(', ')} from ${directory} to ${gmail.store}. You do not log in again.</p>` : nothing}
    ${clashing.map((name) => html`<p>${directory} holds another ${name}, which is not used: the one in ${gmail.store} is. The install leaves both. Changing the Cloud project of ${name} or removing it deletes both. Delete the old file when you no longer need it.</p>`)}
    ${others.map((path) => html`<p>${path} is no account's file. The install leaves it. Delete it when you no longer need it.</p>`)}`;
}

// The values of a form's fields, by their names.
function fields(event) {
  event.preventDefault();
  return Object.fromEntries(new FormData(event.target));
}

function addView(state) {
  return html`
    <form class="installer-form" aria-label="New connection" @submit=${(event) => addConnection(event)}>
      <h3 class="installer-subtitle">New connection</h3>
      <label class="installer-label">Local name <span class="installer-muted">lowercase and hyphens</span>
        <input class="field mono installer-input" name="name" placeholder="work" required></label>
      <label class="installer-label">Google account <span class="installer-muted">the address of the account whose mail Claude reads</span>
        <input class="field mono installer-input" name="email" type="email" placeholder="you@example.com" required></label>
      <label class="installer-label">Cloud project ID <span class="installer-muted">the ID, not the name, as the console's project picker shows it; leave it empty when you have no project yet</span>
        <input class="field mono installer-input" name="project" placeholder="example-project-123456"></label>
      <div><button class="button highlight" type="submit">Add the connection</button></div>
      ${refusedHere(state, (refused) => refused.name === 'gmail-add')}
    </form>`;
}

// Adds the connection the form names, and empties the form once the server took it.
async function addConnection(event) {
  const form = event.target;
  await execute('gmail-add', fields(event));
  if (!installer.refused) form.reset();
}

function connectionView(state, connection) {
  const mine = (refused) => refused.name.startsWith('gmail-') && refused.args.name === connection.name;
  return html`
    <li class="installer-connection" data-health=${connection.health}>
      <div class="installer-target-head">
        <span class="installer-target-name">${connection.name}</span>
        <span class="installer-muted">${connection.email ?? 'no account yet'} · ${connection.project ?? 'no project yet'} · ${connection.scheme} · ${connection.server}</span>
        <span class="chip">${connection.health}${connection.registered ? ' · registered' : ''}</span>
        <button class="button no" ?disabled=${connection.busy} @click=${() => execute('gmail-ask-remove', { name: connection.name })}>Remove</button>
      </div>
      ${removeView(state, connection)}
      <ol class="installer-stages">
        ${connection.stages.map((stage) => html`<li data-state=${stage.state}><span class="chip">${stage.state}</span> ${stage.title}</li>`)}
      </ol>
      <p>${connection.detail}</p>
      ${refusedHere(state, mine)}
      ${connection.stages.map((stage) => stageView(connection, stage))}
    </li>`;
}

// The confirm a connection that holds a client, a login or a registration asks before it is removed.
function removeView(state, connection) {
  if (state.removing !== connection.name) return nothing;
  const name = connection.name;
  const former = state.view.gmail.former;
  const clashes = former.clashing.includes(name);
  return html`
    <div class="installer-own" role="alertdialog" aria-label="Remove ${name}">
      <p>Removing ${name} unregisters ${connection.server} from Claude Code and ${connection.scheme} from brain where they are registered, deletes its client and token and takes it out of install.json. To use ${connection.email ?? 'the account'} again you give its client and log in again.</p>
      ${clashes ? html`<p>It also deletes ${former.directory}/${name}.json, the other client and login of that name.</p>` : nothing}
      <div class="installer-controls">
        <button class="button no" @click=${() => execute('gmail-remove-confirmed', { name })}>Remove ${name}</button>
        <button class="button" @click=${() => execute('gmail-keep')}>Keep it</button>
      </div>
    </div>`;
}

// A stage's controls: open while it is not done, and folded once it is, where the account and the client can change.
function stageView(connection, stage) {
  const body = stageBody(connection, stage.id);
  if (body === nothing) return nothing;
  if (stage.state !== 'done') return html`<div class="installer-stage"><h4 class="installer-subtitle">${stage.title}</h4>${body}</div>`;
  if (stage.id !== 'account' && stage.id !== 'client') return nothing;
  return html`<details class="installer-stage"><summary class="fold">${stage.title}: change it</summary>${body}</details>`;
}

function stageBody(connection, id) {
  if (id === 'account') return accountView(connection);
  if (id === 'client') return clientView(connection);
  if (id === 'login') return loginView(connection);
  if (id === 'check') return checkView(connection);
  return nothing;
}

function accountView(connection) {
  const name = connection.name;
  return html`
    <form class="installer-form" aria-label="Google account and Cloud project" @submit=${(event) => execute('gmail-account', { name, ...fields(event) })}>
      <label class="installer-label">Google account
        <input class="field mono installer-input" name="email" type="email" .value=${connection.email ?? ''} required></label>
      <label class="installer-label">Cloud project ID
        <input class="field mono installer-input" name="project" .value=${connection.project ?? ''} placeholder="example-project-123456"></label>
      <div><button class="button" type="submit">Save</button></div>
    </form>
    <p class="installer-muted">No Cloud project yet: <button class="button" @click=${() => execute('gmail-console', { name, page: 'project' })}>Open</button>
      the console as ${connection.email ?? 'your account'}, name the project brain and press Create. Its ID shows under the name; give it above.</p>
    <p class="installer-muted mono">${connection.projectPage}</p>`;
}

function clientView(connection) {
  const name = connection.name;
  if (connection.console.length === 0) {
    return html`<p class="installer-muted">Give the Cloud project ID first: the steps open the console on it.</p>`;
  }
  return html`
    <ol class="installer-steps">
      ${connection.console.map((step) => html`
        <li><button class="button" @click=${() => execute('gmail-console', { name, page: step.id })}>Open</button>
          <strong>${step.title}.</strong> ${step.click}
          <span class="installer-muted mono">${step.page}</span></li>`)}
    </ol>
    ${connection.clientId ? html`<p class="installer-muted">The client now: ${connection.clientId}</p>` : nothing}
    <label class="installer-label">The client JSON you downloaded
      <input class="field" type="file" accept=".json,application/json" @change=${(event) => pickClient(name, event)}></label>
    <form class="installer-form" aria-label="The client ID and secret" @submit=${(event) => execute('gmail-client-id', { name, ...fields(event) })}>
      <span class="installer-muted">Or paste the client ID and secret from the Clients page.</span>
      <label class="installer-label">Client ID
        <input class="field mono installer-input" name="id" placeholder="123456789012-abc.apps.googleusercontent.com" required></label>
      <label class="installer-label">Client secret
        <input class="field mono installer-input" name="secret" type="password" required></label>
      <div><button class="button" type="submit">Take the client</button></div>
    </form>`;
}

function loginView(connection) {
  const name = connection.name;
  const controls = connection.waiting
    ? html`<button class="button" @click=${() => execute('gmail-cancel', { name })}>Cancel the login</button>`
    : html`<button class="button highlight" ?disabled=${connection.busy || !connection.clientId} @click=${() => execute('gmail-login', { name })}><kbd>l</kbd> Log in with Google</button>`;
  return html`
    <div class="installer-controls">
      ${controls}
      ${connection.fixPage && connection.step === 'login' ? html`<button class="button" @click=${() => execute('gmail-fix', { name })}>Open the page that fixes it</button>` : nothing}
    </div>
    ${troublesView(connection)}`;
}

// The errors Google shows on its own page, where the login never comes back from, each with the page that fixes it.
function troublesView(connection) {
  if (connection.troubles.length === 0) return nothing;
  return html`
    <details class="installer-stage" ?open=${connection.waiting}>
      <summary class="fold">Google shows an error page instead</summary>
      <ul class="installer-steps">
        ${connection.troubles.map((trouble) => html`
          <li><button class="button" @click=${() => execute('gmail-console', { name: connection.name, page: trouble.pageId })}>Open</button>
            <strong>${trouble.code}.</strong> ${trouble.says}</li>`)}
      </ul>
    </details>`;
}

function checkView(connection) {
  const name = connection.name;
  if (connection.step === 'api') {
    return html`
      <div class="installer-controls">
        <button class="button" @click=${() => execute('gmail-fix', { name })}><kbd>o</kbd> Open the page again</button>
        <button class="button highlight" @click=${() => execute('gmail-done', { name })}><kbd>D</kbd> Done</button>
      </div>`;
  }
  if (connection.step === 'check') {
    return html`<button class="button" ?disabled=${connection.busy} @click=${() => execute('gmail-check', { name })}>Check it</button>`;
  }
  return nothing;
}

// The file the user picked is read here and its text goes to the server, which takes the client from it.
async function pickClient(name, event) {
  const file = event.target.files?.[0];
  if (!file) return;
  execute('gmail-client', { name, json: await file.text() });
}

// What to do once the install is done, with the export line the view carries when the data repo is not at the default.
function doneView(view) {
  return html`
    <section id="continue" class="installer-section installer-continue" aria-label="Done">
      <h3 class="installer-subtitle">Done. Next:</h3>
      <ol>
        <li>Open a new terminal.</li>
        <li>Run <code>claude</code> in any project.</li>
        <li><code>brain ui</code> opens brain's window.</li>
        <li><code>brain code</code> opens brain code.</li>
        ${view.exportLine ? html`<li>Add this line to your shell profile: <code>${view.exportLine}</code></li>` : nothing}
      </ol>
      <p class="installer-muted">brain uninstall puts everything back the way it was.</p>
    </section>`;
}

function continueView(state) {
  const view = state.view;
  if (view.status === 'installed') return doneView(view);
  const preview = view.settings.preview;
  const running = busy(state);
  const asks = chosen(state).asks.length;
  return html`
    <section id="continue" class="installer-section installer-continue" aria-label="Continue">
      ${preview ? html`<pre class="installer-summary">${preview.continue}</pre>` : nothing}
      ${asks > 0 ? html`<p class="installer-problem">Choose to replace or keep your own file above first. <button class="button" @click=${showAsk}>Show it</button></p>` : nothing}
      <div class="installer-controls">
        <button class="button yes" ?disabled=${running} @click=${() => execute('install')}><kbd>Enter</kbd> Continue: install brain</button>
        <span class="chip">${view.status}</span>
      </div>
      ${refusedHere(state, (refused) => refused.name === 'install')}
      ${view.status === 'failed' && view.problem ? html`<p class="installer-problem" role="alert">${view.problem}</p>` : nothing}
      ${running ? progressView(view) : nothing}
      <p class="installer-muted">brain uninstall puts everything back the way it was.</p>
    </section>`;
}

// What the install or build does now: its last line, and where each target of the build stands.
function progressView(view) {
  const now = view.log.at(-1) ?? 'starting';
  return html`
    <p class="installer-change-head" role="status">Now: ${now}</p>
    <ul class="installer-progress">
      ${view.build.targets.map((target) => html`<li><span class="chip">${target.status}</span> ${target.name}</li>`)}
    </ul>`;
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
