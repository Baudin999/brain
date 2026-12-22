// brain code's window: the sessions a developer works with agents in, listed on the side, the one in view beside them
// with the agents it sent, and an agent a session sent opened read only in its place, in the view of its kind or as its
// whole conversation, with the agents panel still beside it. It is an interface over sessions: each runs in brain code's
// server, and the window only draws what the server says and sends what the user does.
//
// This module is the window itself: it starts it, hears the server's event stream and ends it. The rest is in modules
// of one concern each: state.js holds the global state and draw(), server.js the reads, viewport.js the panes' scrolling,
// records.js the records and the window's problem, keys.js the keys, draw.js the drawing, and sessions.js, turns.js,
// answers.js, executes.js, agents.js, views.js, navigate.js, past.js, images.js and quoting.js the actions.
//
// The server says on the window's event stream which session changed; the window then reads only the events past those
// it has. Nothing an agent does picks a session or opens a page, and a new agent or round only marks its session. A
// permission request that comes, and a question a session asks, is a new message the same way: it scrolls the
// conversation in view to it only when that was at its end, and it never picks its session or opens the page of open
// questions; its session's row says it asks. The text the session's agent is writing comes with its conversation until
// it is an event of it, and scrolls the same way. While the running processes of a session are folded out, the sessions
// read again each second, so they come and go as they do. Once a newer build of brain code is published, the head of the
// sessions shows the reload button, disabled while a session runs and highlighted once none does; a click puts the
// server on the new build, every session with it, and this window moves onto it in place, on the session that was in
// view. While an agent of the session in view runs, the window draws again every few seconds, so how long it has run
// counts on by itself.
import { state, draw, paintWith } from '/state.js';
import { READ_BUDGET_MS, sendRecords, timed } from '/records.js';
import { ask, readSessionConversation, readSessions, readShown } from '/server.js';
import { scrolled } from '/viewport.js';
import { listenToKeys } from '/keys.js';
import { paint } from '/draw.js';
import { pick } from '/sessions.js';
import { foldAway } from '/turns.js';
import { focusMoved, heardFrame } from '/views.js';
import { heardRun } from '/executes.js';
import { draggedOver, dropped, openImage, pasted } from '/images.js';
import { readQuote } from '/quoting.js';

const SESSION_KEY = 'code.session';
const RECORDS_SEND_MS = 10000;
// How often the sessions read again while a session's processes are folded out, so they show as they come and go.
const FOLD_READ_MS = 1000;
// How often the window draws again while an agent of the session in view runs, so its running time, counted in
// minutes, counts on: often enough that a minute shows a few seconds late at most, rarely enough that a long
// conversation is not drawn every second.
const TICK_MS = 5000;

// The server said a session changed: the list reads again, and what is in view of it, its conversation and agents or
// the open agent, reads what is new. What is new is drawn at once, and a pane that was at its end follows it.
async function changed(id) {
  await timed('session.changed', id, READ_BUDGET_MS, async () => {
    await readSessions();
    if (id !== state.selected) return;
    await readShown();
  });
}

// The text the session's agent is writing grew: only its conversation reads again, and only while it is in view. The
// sessions and the agents it sent have not changed by it.
async function streamed(id) {
  if (id !== state.selected || state.agent) return;
  await timed('session.streamed', id, READ_BUDGET_MS, () => readSessionConversation(id));
}

// While a fold is out, the sessions read again, so its processes and how long each is idle show as they change; and
// while a reload waits for a session's processes, so the reload button lights once none runs, since a process that ends
// says nothing. Everything else a reload waits for, a turn, an agent, a request or a question, ends with a change the
// server says, so a reload that waits on none of them reads nothing.
function readOften() {
  if (state.closed) return;
  if (state.fold !== null) {
    timed('processes.read', state.fold, READ_BUDGET_MS, readSessions);
    return;
  }
  if (state.reload !== 'running') return;
  if (!state.sessions.some((session) => session.alive && session.running.length > 0)) return;
  timed('reload.read', '', READ_BUDGET_MS, readSessions);
}

// While an agent of the session in view runs, the window draws again, so how long it has run counts on by itself.
function tick() {
  if (state.closed || !state.selected) return;
  const agents = state.sent.get(state.selected) || [];
  if (!agents.some((sent) => sent.state === 'running')) return;
  draw();
}

function heard(event, data) {
  if (event === 'session') changed(data);
  if (event === 'text') streamed(data);
  if (event === 'started') readSessions().then(() => pick(data));
  if (event === 'build') timed('build.published', '', READ_BUDGET_MS, readSessions);
  if (event === 'theme') windowSwapTheme(draw);
  if (event === 'close') shut('brain code opened in a newer window.', true);
  if (event === 'moved') move(data);
}

// The server handed this window on to its successor on a newer build: the window goes to the successor's launch URL,
// whose page trades the launch code, and shows the session that was in view. It neither closes nor says it stopped.
function move(url) {
  if (state.closed) return;
  state.closed = 'brain code moves onto its new build.';
  windowForget(SESSION_KEY);
  location.replace(url);
}

function ended(why) {
  if (why === 'session') {
    shut('This window’s session ended. Run brain code again.');
    return;
  }
  shut('brain code’s server stopped, and every session with it. Run brain code again.', true);
}

function shut(message, closeWindow) {
  if (state.closed) return;
  state.closed = message;
  windowForget(SESSION_KEY);
  if (closeWindow) window.close();
  draw();
}

// A click outside the fold of running processes folds it away.
function clicked(event) {
  if (state.fold === null) return;
  if (event.target.closest('.process-fold')) return;
  foldAway();
}

async function boot() {
  const session = await windowLaunch(SESSION_KEY);
  if (!session) {
    shut('This window has no key. Run brain code again.');
    return;
  }
  document.title = session.title;
  listenToKeys();
  // The Quote button follows the selection as a scroll moves it, before the pane scrolled says whether it is stuck.
  document.addEventListener('scroll', readQuote, true);
  document.addEventListener('scroll', scrolled, true);
  document.addEventListener('selectionchange', readQuote);
  window.addEventListener('resize', readQuote);
  document.addEventListener('paste', pasted);
  document.addEventListener('dragover', draggedOver);
  document.addEventListener('drop', dropped);
  document.addEventListener('click', clicked);
  window.addEventListener('message', heardFrame);
  window.addEventListener('message', heardRun);
  window.addEventListener('blur', () => setTimeout(focusMoved));
  window.addEventListener('focus', focusMoved);
  document.addEventListener('focusin', focusMoved);
  document.addEventListener('open-image', openImage);
  windowListen(heard, ended, () => state.closed !== null);
  await timed('window.start', '', null, async () => {
    const listed = await ask('/api/agents');
    state.agents = listed.agents;
    state.settings = await ask('/api/settings');
    await readSessions();
  });
  // A window a reload opened shows the session the one before it showed.
  if (state.opened) await pick(state.opened);
}

paintWith(paint);
window.addEventListener('pagehide', () => {
  sendRecords(true);
  windowBye();
});
setInterval(() => sendRecords(false), RECORDS_SEND_MS);
setInterval(readOften, FOLD_READ_MS);
setInterval(tick, TICK_MS);
boot();
