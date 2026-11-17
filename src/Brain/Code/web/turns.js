// What a session runs: its agent's turn, which Ctrl+C or the composer's stop interrupts, as in a terminal, and the
// processes its agent started. While an agent the session sent still runs, which Claude Code stops with the turn, the
// window names each and asks first, and only the user's stop interrupts. The processes that still run fold out of a chip
// in the session's head, over its conversation, and fold away on Esc or a click outside.
import { state, draw, selectedSession } from '/state.js';
import { act } from '/records.js';
import { ask, readSessions } from '/server.js';

// Ends the turn of a session, as Ctrl+C does in a terminal; the composer says it stops at once, until the server says the
// turn ended.
async function interrupt(session) {
  state.stopping.add(session.id);
  draw();
  await act('session.interrupt', session.id, null, async () => {
    try {
      await ask('/api/interrupt', { session: session.id });
      await readSessions();
    } catch (error) {
      state.stopping.delete(session.id);
      throw error;
    }
  });
}

export function isStopping(session) {
  return state.stopping.has(session.id);
}

// The agents a session sent that still run, each by its type and what it was asked, as the server lists them.
function runningAgents(session) {
  const running = [];
  for (const sent of state.sent.get(session.id) || []) {
    if (sent.state !== 'running') continue;
    running.push({ kind: sent.type, what: sent.description });
  }
  return running;
}

// The user asked to stop a session's turn: at once, unless agents it sent still run, which the turn would stop too;
// then the window names them and asks first.
export function askInterrupt(session) {
  if (runningAgents(session).length === 0) {
    interrupt(session);
    return;
  }
  act('session.interrupt.ask', session.id, null, async () => {
    state.confirming = session.id;
  });
}

// What the stop confirm of a session shows, or null when no interrupt of it waits for the user's word.
export function confirmOf(session) {
  if (state.confirming !== session.id) return null;
  return { work: runningAgents(session), stopping: isStopping(session) };
}

export async function confirmInterrupt(session) {
  await interrupt(session);
  state.confirming = null;
  draw();
}

export function keepRunning(session) {
  act('session.interrupt.keep', session.id, null, async () => {
    state.confirming = null;
  });
}

// The session in view whose turn Ctrl+C interrupts: its own page shows, and its agent works.
export function interruptible() {
  if (state.agent) return null;
  const session = selectedSession();
  if (!session || !session.alive || !session.working) return null;
  return session;
}

// Folds the session's running processes out over its conversation, or away again.
export function fold(session) {
  act('processes.fold', session.id, null, async () => {
    if (state.fold === session.id) {
      state.fold = null;
      return;
    }
    state.fold = session.id;
  });
}

export function folded(session) {
  return state.fold === session.id;
}

export function foldAway() {
  act('processes.fold.away', state.fold, null, async () => {
    state.fold = null;
  });
}

function endingKey(session, job) {
  return `${session.id} ${job.pid}`;
}

export function isEnding(session, job) {
  return state.ending.has(endingKey(session, job));
}

// The user's stop of one process the session's agent started, with everything below it; the session and its turn go
// on. It is on its way until the list read again; one gone already just leaves the list.
export async function endProcess(session, job) {
  const key = endingKey(session, job);
  state.ending.add(key);
  draw();
  await act('process.end', key, null, async () => {
    try {
      await ask('/api/end-process', { session: session.id, pid: job.pid });
      await readSessions();
    } finally {
      state.ending.delete(key);
    }
  });
}

// While the processes are folded out, Esc folds them away.
export function foldKeyed(event) {
  if (event.key !== 'Escape') return;
  event.preventDefault();
  event.stopPropagation();
  foldAway();
}
