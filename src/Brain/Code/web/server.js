// What the window reads from the server: the sessions, a conversation's events past those it has, the agents a session
// sent and an open agent's view. A read of one key runs once at a time; asked for while it runs, it runs once more
// after, so every caller's draw holds what was last read.
import { state, conversationOf } from '/state.js';

// The reads under way, by key: { again, done }, where again says another was asked for while one ran, and done settles
// when the last read of the key ended.
const reading = new Map();

// A call whose refusal throws, with the server's reason; with a body it posts it as JSON.
export async function ask(path, sent) {
  let options = {};
  if (sent !== undefined) options = { method: 'POST', body: JSON.stringify(sent) };
  const { ok, body } = await windowCall(path, options);
  if (!ok) throw new Error(body.error);
  return body;
}

export async function readSessions() {
  const listed = await ask('/api/sessions');
  state.sessions = listed.sessions;
  state.project = listed.project;
  state.reload = listed.reload ?? null;
  state.opened = listed.opened ?? null;
  for (const session of state.sessions) {
    // An interrupt claude refused shows as the session's problem while its turn still runs: Stop works again.
    if (session.problem) state.stopping.delete(session.id);
    if (session.working) continue;
    state.stopping.delete(session.id);
    // A turn that ended by itself leaves nothing to confirm.
    if (state.confirming === session.id) state.confirming = null;
  }
  // A fold with nothing left in it, or of a session that went, folds away.
  const folded = state.sessions.find((one) => one.id === state.fold);
  if (!folded || folded.running.length === 0) state.fold = null;
  // A folder no session runs in any more has no workspace here.
  const folders = new Set(state.sessions.map((session) => session.cwd));
  for (const folder of state.workspaces.keys()) {
    if (!folders.has(folder)) state.workspaces.delete(folder);
  }
}

// Runs the read work under key, unless one runs: then it runs once more after that one ended. Both callers wait for the
// last read, so the draw each makes after its call holds what was read.
function once(key, work) {
  const running = reading.get(key);
  if (running) {
    running.again = true;
    return running.done;
  }
  const run = { again: false, done: null };
  reading.set(key, run);
  run.done = (async () => {
    try {
      do {
        run.again = false;
        await work();
      } while (run.again);
    } finally {
      reading.delete(key);
    }
  })();
  return run.done;
}

// Reads a conversation's events past those it has, in the reading the server gave it. When the server's reading is a new
// one, its transcript written anew or another file, the server sends every event from the first, and they replace the
// ones the window had. The text the agent is writing now comes with it, until it is one of the events.
function readConversation(key, path) {
  return once(`conversation:${key}`, async () => {
    const conversation = conversationOf(key);
    const generation = encodeURIComponent(conversation.generation || '');
    const read = await ask(`${path}&from=${conversation.events.length}&generation=${generation}`);
    conversation.found = read.found;
    conversation.live = read.live || null;
    conversation.queued = read.queued || [];
    if (read.from === 0) conversation.events = [];
    conversation.generation = read.generation;
    if (read.from === conversation.events.length) conversation.events.push(...read.events);
  });
}

// Reads the conversation of the session session.
export function readSessionConversation(session) {
  return readConversation(session, `/api/conversation?session=${session}`);
}

// Reads the agents the session sent.
function readSent(session) {
  return once(`sent:${session}`, async () => {
    const read = await ask(`/api/sent?session=${session}`);
    state.sent.set(session, read.agents);
  });
}

// Reads the statistics of the session.
function readStats(session) {
  return once(`stats:${session}`, async () => {
    state.stats.set(session, await ask(`/api/stats?session=${session}`));
  });
}

// Reads the view of the agent the session's call tool sent.
function readView(session, tool) {
  return once(`view:${tool}`, async () => {
    const read = await ask(`/api/sent-agent?session=${session}&tool=${encodeURIComponent(tool)}`);
    state.views.set(tool, read);
  });
}

// Reads what is in view: the session's conversation, or the open agent's view and, on its other side, its
// conversation; the agents the session sent, which both draw; and its statistics while the panel shows.
export async function readShown() {
  if (!state.selected) return;
  const session = state.selected;
  const reads = [readSent(session)];
  if (state.settings.stats) reads.push(readStats(session));
  if (!state.agent) reads.push(readSessionConversation(session));
  if (state.agent) reads.push(readView(session, state.agent.id));
  if (state.agent?.shows === 'conversation') {
    const tool = encodeURIComponent(state.agent.id);
    reads.push(readConversation(state.agent.id, `/api/subagent?session=${session}&tool=${tool}`));
  }
  await Promise.all(reads);
}
