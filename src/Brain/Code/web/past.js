// The history modal over the window: the open agent's past sessions in the window's project, and the conversation of
// one of them, read only.
import { state, draw } from '/state.js';
import { act } from '/records.js';
import { ask } from '/server.js';

// Opens the history of the open agent's past sessions in the window's project, and reads the list.
export async function showHistory() {
  const folder = state.project;
  state.history = { folder, sessions: null, open: null, problem: null };
  draw();
  await act('history.open', folder, null, async () => {
    try {
      const listed = await ask(`/api/history?folder=${encodeURIComponent(folder)}`);
      state.history.sessions = listed.sessions;
    } catch (error) {
      state.history.problem = error.message;
      state.history.sessions = [];
    }
  });
}

// Reads the conversation of a past session into the modal.
export async function readPast(past) {
  const history = state.history;
  history.open = { id: past.id, title: past.title, conversation: null };
  history.problem = null;
  draw();
  await act('history.read', past.id, null, async () => {
    try {
      history.open.conversation = await ask(`/api/history-session?folder=${encodeURIComponent(history.folder)}&id=${encodeURIComponent(past.id)}`);
    } catch (error) {
      history.open = null;
      history.problem = error.message;
    }
  });
}

export function leavePast() {
  state.history.open = null;
  draw();
}

export function closeHistory() {
  state.history = null;
  draw();
}

// The history owns the keys while it is open: Esc leaves the conversation for the list, and from the list closes it.
export function historyKeyed(event) {
  event.stopPropagation();
  if (event.key !== 'Escape') return;
  event.preventDefault();
  if (state.history.open) leavePast();
  else closeHistory();
}
