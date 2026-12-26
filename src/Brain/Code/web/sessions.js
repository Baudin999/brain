// What the user does with the sessions of the list: picks one into view, renames it, starts one, says his words to it,
// closes it, and reloads every session onto a newer build. Close asks first, in a modal that names the session; Keep,
// Esc or a click outside leaves it running.
import { state, draw, viewsShown, selectedSession } from '/state.js';
import { noteSaid } from '/queued.js';
import { act, READ_BUDGET_MS } from '/records.js';
import { ask, readSessions, readShown } from '/server.js';
import { pin } from '/viewport.js';
import { openWorkspace } from '/views.js';
import { nameProblem } from '/components/session-list.js';

export async function pick(id) {
  await act('session.pick', id, READ_BUDGET_MS, async () => {
    state.fold = null;
    state.selected = id;
    state.agent = null;
    state.panel = null;
    state.page = 'session';
    await readShown();
    pin('#conversation');
    pin('.code-agents');
    if (viewsShown()?.code) await openWorkspace();
  });
}

export function startRename(id) {
  state.renaming = { id, problem: null, focus: true };
  draw();
}

export function cancelRename() {
  if (!state.renaming) return;
  state.renaming = null;
  draw();
}

// Applies the name the user wrote: a name that breaks the rule, or that the server refuses, stays in the field with why.
export async function rename(session, name) {
  const problem = nameProblem(name, session, state.sessions);
  if (problem) {
    state.renaming.problem = problem;
    draw();
    return;
  }
  const started = state.renaming;
  await act('session.rename', session.id, null, async () => {
    let refusal = null;
    try {
      await ask('/api/rename', { session: session.id, name: name.trim() });
    } catch (error) {
      refusal = error.message;
    }
    // The field may have closed, or moved to another row, while the server answered.
    if (state.renaming !== started) return;
    if (refusal === null) {
      state.renaming = null;
      return;
    }
    started.problem = refusal;
  });
}

export async function start(agent) {
  await act('session.start', agent, null, async () => {
    const started = await ask('/api/start', { agent });
    await readSessions();
    await pick(started.id);
  });
}

export async function say(words, images) {
  const session = selectedSession();
  const sent = await act('session.say', `${state.selected} ${images.length}`, null, async () => {
    await ask('/api/say', { session: state.selected, words, images });
    return true;
  });
  if (sent === true) noteSaid(session, words, images);
  return sent === true;
}

// The user pressed a session's Close: the window names the session and asks first.
export function askClose(session) {
  act('session.close.ask', session.id, null, async () => {
    state.closing = session.id;
  });
}

export function keepOpen() {
  act('session.close.keep', state.closing, null, async () => {
    state.closing = null;
  });
}

export function confirmClose(session) {
  state.closing = null;
  close(session);
}

async function close(session) {
  await act('session.close', session.id, null, async () => {
    await ask('/api/close', { session: session.id });
    state.conversations.delete(session.id);
    state.sent.delete(session.id);
    if (state.selected === session.id) {
      state.selected = null;
      state.agent = null;
    }
    await readSessions();
  });
}

// The user's reload onto the newer build: the server hands every session to its successor, with the one in view, and
// says moved once the successor serves, so this window goes on there on the same session. A refusal, as a session that
// started to run, shows as the window's problem.
export async function reload() {
  state.reloading = true;
  draw();
  await act('reload', state.selected ?? '', null, async () => {
    try {
      await ask('/api/reload', { session: state.selected });
    } catch (error) {
      state.reloading = false;
      throw error;
    }
  });
}

// The close confirm owns the keys while it asks: Esc keeps the session, and no key reaches the page under it.
export function closeKeyed(event) {
  event.stopPropagation();
  if (event.key !== 'Escape') return;
  event.preventDefault();
  keepOpen();
}
