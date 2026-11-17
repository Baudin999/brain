// The user's answers to what a session asks him: a permission request, allowed or denied with his words, and the
// questions of a brain ask, answered or closed unanswered. Each is on its way until the list read again; only his own
// press sends it, and it moves nothing else.
import { state, draw } from '/state.js';
import { act } from '/records.js';
import { ask, readSessions } from '/server.js';

function answerKey(session, request) {
  return `${session.id} ${request.id}`;
}

export function isAnswering(session, request) {
  return state.answering.has(answerKey(session, request));
}

// The user's answer to a permission request: allow, or deny with his words.
export async function answer(session, request, allow, words) {
  const key = answerKey(session, request);
  let verdict = 'deny';
  if (allow) verdict = 'allow';
  state.answering.add(key);
  draw();
  await act('permission.answer', `${key} ${verdict}`, null, async () => {
    try {
      await ask('/api/answer', { session: session.id, ask: request.id, allow, words });
      await readSessions();
    } finally {
      state.answering.delete(key);
    }
  });
}

// The user's word on the questions of a session's brain ask, posted to path. True once the server took it.
async function settle(session, asked, name, path, body) {
  const key = answerKey(session, asked);
  state.answering.add(key);
  draw();
  const took = await act(name, key, null, async () => {
    try {
      await ask(path, { session: session.id, ask: asked.id, ...body });
      await readSessions();
      return true;
    } finally {
      state.answering.delete(key);
    }
  });
  return took === true;
}

// His answers to the questions.
export function reply(session, asked, replies) {
  return settle(session, asked, 'question.reply', '/api/reply', { replies });
}

// His word that he closes the questions unanswered, so the composer is his as it was.
export function dismiss(session, asked) {
  return settle(session, asked, 'question.dismiss', '/api/dismiss', {});
}
