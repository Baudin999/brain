// Terminals: a buffer of the terminal kind is a shell of the opened project, the user's login shell started in its
// folder on a real terminal the workspace's server holds. terminal.open, t in the tree or the reader, opens a new one
// as a tab beside the files every time, and the tabs' commands reach it as they reach a file. Closing its tab ends its
// shell, and every shell ends with the server.
//
// The host, brain code's window, may execute terminal.open too, with commands an agent gave and the user pressed Run on:
// the new terminal runs them one at a time before its shell is his, and stops at the first that fails. Once they ended,
// the terminal's stream says how, and the workspace tells the host, which tells the agent of a command that failed.
// Closing the tab before they ended tells the host the run stopped, and the agent hears nothing.
//
// A shell wants every key, so while a terminal is current the main pane's focus is the terminal's own, which holds the
// keys: each goes to the shell but the terminal's few bindings, Alt+Escape, which leaves it for the tree, and Alt+] and
// Alt+[, which step to the next and the previous tab. Tab from the tree goes back in. What the shell is typed is the
// shell's, not the workspace's, so it is no command.
//
// The view mounts xterm.js once per terminal, on the first paint that shows it, and keeps it across redraws, so a
// terminal keeps its scrollback as its tab comes and goes, apart from the reader's scroll memory. It draws with xterm's
// WebGL renderer, since its DOM renderer writes inline styles the page's policy refuses, in the stylebook's
// --terminal- colours and the monospace font. The agent never types into a terminal.
'use strict';

const TERMINAL_KIND = 'terminal';
const TERMINAL_SCROLLBACK = 10000;
// The most one call types into the shell, well under the most a call's body may hold.
const TERMINAL_CHUNK = 16 * 1024;

// The colours xterm takes, each the stylebook's --terminal- token of its kind; a bright colour is its colour's own.
const TERMINAL_THEME = {
  background: '--terminal-background',
  foreground: '--terminal-foreground',
  cursor: '--terminal-cursor',
  cursorAccent: '--terminal-background',
  selectionBackground: '--terminal-selection',
  black: '--terminal-black',
  red: '--terminal-red',
  green: '--terminal-green',
  yellow: '--terminal-yellow',
  blue: '--terminal-blue',
  magenta: '--terminal-magenta',
  cyan: '--terminal-cyan',
  white: '--terminal-white',
  brightBlack: '--terminal-bright-black',
  brightRed: '--terminal-red',
  brightGreen: '--terminal-green',
  brightYellow: '--terminal-yellow',
  brightBlue: '--terminal-blue',
  brightMagenta: '--terminal-magenta',
  brightCyan: '--terminal-cyan',
  brightWhite: '--terminal-bright-white',
};

// Each terminal's view by its number: its xterm, its element and its stream. It is the view's own memory, not the
// workspace's, kept from the paint that mounts it until its tab is gone.
const terminalViews = new Map();
// The theme sheet the terminals were last coloured by, so a theme switch colours them again.
let terminalSheet = null;
// Whether the window draws WebGL, once a terminal asked.
let terminalHasWebgl = null;

// Opens a new terminal, which first runs commands when the host gives any; ran names the host's run of them.
async function terminalOpen(ws, { commands = [], ran = null } = {}) {
  const { id } = await ask('/api/terminal/open', { columns: 80, rows: 24, commands });
  const buffer = { kind: TERMINAL_KIND, path: `terminal:${id}`, id, ran };
  ws.buffers.push(buffer);
  await showBuffer(ws, buffer);
  ws.focus = 'terminal';
}

// Leaves the terminal for the tree, showing the tree when it was hidden, so the workspace's keys apply again.
function terminalLeave(ws) {
  ws.layout.tree = true;
  ws.focus = 'tree';
}

// Ends the terminal's shell. A run of the host's commands whose chain had not ended stops with it, which the host
// hears; an end the shell says as it goes is not heard.
function terminalClose(ws, buffer) {
  const view = terminalViews.get(buffer.id);
  if (buffer.ran && !view?.chained) tellHost({ workspace: 'stopped', ...buffer.ran });
  if (view) view.closing = true;
  return ask('/api/terminal/close', { id: buffer.id });
}

function terminalView(ws) {
  if (ws.current?.kind !== TERMINAL_KIND) return nothing;
  return html`<div class="ws-terminal" id="terminal"></div>`;
}

// The colours of the stylebook's tokens, as the browser resolves them in the theme now on the page.
function terminalTheme() {
  const theme = {};
  for (const [name, token] of Object.entries(TERMINAL_THEME)) theme[name] = resolved(token);
  return theme;
}

// The keys the terminal keeps from its shell: its bindings in the keymap.
function terminalBound(event) {
  const key = keyName(event);
  return keymap.some((binding) => binding.focus === 'terminal' && binding.key === key);
}

// Mounts xterm for terminal id in place: it types into the shell, tells the server its size, and writes what the
// shell says, from the first the server kept.
function terminalMount(id, place) {
  const element = document.createElement('div');
  element.className = 'ws-terminal-screen';
  place.replaceChildren(element);
  const font = getComputedStyle(place);
  const term = new Terminal({
    fontFamily: font.fontFamily,
    fontSize: parseFloat(font.fontSize),
    scrollback: TERMINAL_SCROLLBACK,
    theme: terminalTheme(),
  });
  const fit = new FitAddon.FitAddon();
  term.loadAddon(fit);
  terminalRenderer(term);
  term.open(element);
  term.attachCustomKeyEventHandler((event) => !terminalBound(event));
  const view = { term, fit, element, stream: new AbortController(), sizing: null, typed: '', typing: null };
  term.onData((data) => terminalType(id, view, data));
  term.onResize(({ cols, rows }) => ask('/api/terminal/size', { id, columns: cols, rows }).catch(() => null));
  view.sizing = new ResizeObserver(() => terminalFit(view));
  view.sizing.observe(element);
  terminalListen(id, view);
  return view;
}

// Draws with WebGL, mounted again when the context is lost. Without WebGL xterm draws with its DOM renderer, whose
// colours the page's policy refuses.
function terminalRenderer(term) {
  if (!terminalWebgl()) return;
  const webgl = new WebglAddon.WebglAddon();
  webgl.onContextLoss(() => {
    webgl.dispose();
    terminalRenderer(term);
  });
  term.loadAddon(webgl);
}

// Whether the window draws WebGL 2, as xterm's WebGL renderer needs: asked once.
function terminalWebgl() {
  if (terminalHasWebgl === null) terminalHasWebgl = document.createElement('canvas').getContext('webgl2') !== null;
  return terminalHasWebgl;
}

// Fits the terminal to its pane, while the pane is on the page.
function terminalFit(view) {
  if (!view.element.isConnected) return;
  view.fit.fit();
}

// Types into the shell in order: what is typed while a call is out goes with the next one.
async function terminalType(id, view, data) {
  view.typed += data;
  if (view.typing) return;
  while (view.typed) {
    const sent = view.typed.slice(0, TERMINAL_CHUNK);
    view.typed = view.typed.slice(sent.length);
    view.typing = ask('/api/terminal/input', { id, data: sent }).catch(() => null);
    await view.typing;
  }
  view.typing = null;
}

// Writes what the shell says until its stream ends: the shell ended, the tab closed, or the server is gone.
async function terminalListen(id, view) {
  try {
    const response = await fetch(`/api/terminal/output?id=${encodeURIComponent(id)}`, {
      headers: { [WINDOW_SESSION]: windowState.token },
      signal: view.stream.signal,
    });
    if (!response.ok) return;
    await windowReadEvents(response.body.getReader(), (event, data) => terminalHeard(id, view, event, data));
  } catch {
    // The stream ended with its tab or its server.
  }
}

function terminalHeard(id, view, event, data) {
  if (event === 'output') view.term.write(Uint8Array.from(atob(data), (letter) => letter.charCodeAt(0)));
  if (event === 'ended') view.term.write('\r\n[the shell ended]\r\n');
  if (event === 'chain') terminalRan(id, view, JSON.parse(data));
}

// Tells the host how the commands it gave terminal id ended: the command they ended on, its exit code and its output;
// nothing once its tab is closing, since the host heard the run stopped.
function terminalRan(id, view, end) {
  view.chained = true;
  if (view.closing) return;
  const buffer = workspace.buffers.find((one) => one.kind === TERMINAL_KIND && one.id === id);
  if (!buffer?.ran) return;
  tellHost({ workspace: 'ran', ...buffer.ran, at: end.at, exit: end.exit, tail: end.tail });
}

// Lets go of the view of each terminal whose tab is gone: its stream, its sizing and its xterm.
function terminalForget() {
  for (const [id, view] of terminalViews) {
    if (workspace.buffers.some((buffer) => buffer.kind === TERMINAL_KIND && buffer.id === id)) continue;
    view.stream.abort();
    view.sizing.disconnect();
    view.term.dispose();
    terminalViews.delete(id);
  }
}

// Colours every terminal again once the theme sheet on the page is another.
function terminalRecolour() {
  const sheets = document.querySelectorAll('link[data-theme]');
  const sheet = sheets[sheets.length - 1]?.href ?? null;
  if (sheet === terminalSheet) return;
  terminalSheet = sheet;
  for (const view of terminalViews.values()) view.term.options.theme = terminalTheme();
}

// Puts the current terminal's xterm in its place, mounting it on its first paint, and gives it the keys while the
// terminal has them.
function terminalPainted(host) {
  terminalForget();
  terminalRecolour();
  const place = host.querySelector('#terminal');
  if (!place) return;
  const id = workspace.current.id;
  if (!terminalViews.has(id)) terminalViews.set(id, terminalMount(id, place));
  const view = terminalViews.get(id);
  if (view.element.parentElement !== place) place.replaceChildren(view.element);
  terminalFit(view);
  const keys = workspace.focus === 'terminal' && !workspace.away;
  const holds = view.element.contains(document.activeElement);
  if (keys && !holds) view.term.focus();
  if (!keys && holds) view.term.blur();
}

// The terminal's keys apply where its tab can be opened from, the two panes.
const terminalKeys = (key) => ['tree', 'reader'].map((focus) => ({ key, focus, command: 'terminal.open' }));

plugin({
  name: 'terminal',
  holds: ['terminal'],
  hosted: ['terminal.open'],
  commands: [
    { name: 'terminal.open', title: 'Terminal: open a new one', budget: 200, run: terminalOpen },
    { name: 'terminal.leave', title: 'Terminal: leave it for the tree', run: terminalLeave },
  ],
  keys: [
    ...terminalKeys('t'),
    { key: 'Alt+Escape', focus: 'terminal', command: 'terminal.leave' },
    { key: 'Alt+]', focus: 'terminal', command: 'buffer.next' },
    { key: 'Alt+[', focus: 'terminal', command: 'buffer.previous' },
  ],
  views: [{ slot: 'main', draw: terminalView, painted: terminalPainted }],
  kinds: [{ name: TERMINAL_KIND, focus: 'terminal', label: (buffer) => `terminal ${buffer.id}`, close: terminalClose }],
});
