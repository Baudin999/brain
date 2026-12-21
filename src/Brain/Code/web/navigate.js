// Where the window looks, beside the session in view: the page of every open question, the settings and what they
// choose to draw, which the server keeps, and the information panel on the right, which shows the tool call the user
// last clicked and changes on no other act.
import { state, shownKey } from '/state.js';
import { act } from '/records.js';
import { ask, readShown } from '/server.js';

export async function showSettings() {
  await act('settings.open', '', null, async () => {
    state.page = 'settings';
  });
}

export async function showQuestions() {
  await act('questions.open', '', null, async () => {
    state.page = 'questions';
  });
}

// Turns one kind of the second flow on or off, and the server keeps the choice.
export async function setKind(id, on) {
  await act('settings.set', `${id} ${on}`, null, async () => {
    state.settings = await ask('/api/settings', { ...state.settings, [id]: on });
  });
}

// Draws the agents panel as a flow or as a list, and the server keeps the choice.
export async function setShows(shows) {
  await act('settings.set', `agents ${shows}`, null, async () => {
    state.settings = await ask('/api/settings', { ...state.settings, agents: shows });
  });
}

// The user clicked a tool call: the panel shows it, in the conversation in view.
export async function openCall(call) {
  await act('panel.open', call.id, null, async () => {
    state.panel = { key: shownKey(), id: call.id };
  });
}

// The user closed the panel.
export async function closePanel() {
  await act('panel.close', '', null, async () => {
    state.panel = null;
  });
}

// Shows or hides the statistics panel of the session in view, and the server keeps the choice; shown, it reads at once.
export async function toggleStats() {
  const stats = !state.settings.stats;
  await act('stats.toggle', String(stats), null, async () => {
    state.settings = await ask('/api/settings', { ...state.settings, stats });
    if (stats) await readShown();
  });
}

// The statistics panel sums the session, 'together', or breaks it up by agent, 'apart', and the server keeps the choice.
export async function setTotals(totals) {
  await act('stats.totals', totals, null, async () => {
    state.settings = await ask('/api/settings', { ...state.settings, totals });
  });
}
