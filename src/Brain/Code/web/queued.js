// The words the user said to a session while it was working, which it has not taken yet. The window keeps each from the
// press of Send, in the order said, until the session's conversation holds its user event: claude takes queued words
// one by one, in order, and each becomes one user event. Until then the conversation draws it as a queued message. Words
// said to a session that was waiting are kept the same way, so the count stays right, but are never drawn as queued.
import { state, conversationOf } from '/state.js';

// How long words stay drawn as queued once the session no longer works: claude starts the turn of queued words at once,
// so words still unread after this are not coming.
const GRACE_MS = 4000;

function userEvents(events) {
  return events.filter((event) => event.kind === 'user').length;
}

// Notes the words just said to a session, queued when it was working. The words the conversation already holds are let go.
export function noteSaid(session, words, images) {
  const have = userEvents(conversationOf(session.id).events);
  const kept = state.said.get(session.id) || { base: have, list: [] };
  const taken = Math.min(kept.list.length, Math.max(0, have - kept.base));
  kept.list.splice(0, taken);
  kept.base += taken;
  if (kept.list.length === 0) {
    kept.base = have;
  }

  kept.list.push({ words, images: images.length, queued: session.working, at: Date.now() });
  state.said.set(session.id, kept);
}

// The words of the session not yet in its conversation and drawn as queued.
export function queuedOf(session, events) {
  const kept = state.said.get(session.id);
  if (!kept || !session.alive) return [];
  const taken = userEvents(events) - kept.base;
  const waiting = kept.list.slice(Math.max(0, taken));
  const now = Date.now();
  return waiting.filter((said) => said.queued && (session.working || now - said.at < GRACE_MS));
}
