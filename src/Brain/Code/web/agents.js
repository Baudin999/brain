// An agent a session sent, opened read only in the session's place, in the view of its kind or as its whole
// conversation, with the agents panel still beside it. enterAgent and leaveAgent are the one way in and out of an agent:
// what was read of an agent the user left is forgotten.
import { state, draw } from '/state.js';
import { act, READ_BUDGET_MS } from '/records.js';
import { readShown } from '/server.js';
import { pin, scroller } from '/viewport.js';

// Puts the agent the selected session's call tool sent in view, as shows says, 'happened' or 'conversation', and reads it;
// what was read of another agent open before it is forgotten.
async function enterAgent(tool, shows) {
  const sent = (state.sent.get(state.selected) || []).find((one) => one.tool === tool);
  if (state.agent && state.agent.id !== tool) forgetAgent(state.agent.id);
  state.agent = { id: tool, name: sent?.type, shows };
  await readShown();
}

// Takes the open agent out of view, back to the session, and forgets what was read of it.
async function leaveAgent() {
  forgetAgent(state.agent.id);
  state.agent = null;
  await readShown();
}

// Drops what was read of an agent the user left: its view and its conversation.
function forgetAgent(tool) {
  state.conversations.delete(tool);
  state.views.delete(tool);
}

// Opens the agent the selected session's call tool sent, in the view of its kind.
// A step the click names is scrolled to in the view, once it is drawn.
export async function openAgent(tool, step) {
  await act('agent.open', tool, READ_BUDGET_MS, async () => {
    await enterAgent(tool, 'happened');
    if (step) scrollToStep(step);
  });
}

// Scrolls the open agent's view to its trail step by key, once it is drawn.
function scrollToStep(step) {
  requestAnimationFrame(() => {
    const found = [...document.querySelectorAll('.trail-step')].find((one) => one.dataset.step === step);
    if (found) found.scrollIntoView({ block: 'start' });
  });
}

// Shows the open agent's view of its kind, 'happened', or its whole conversation, 'conversation'.
export async function show(shows) {
  await act('agent.show', shows, READ_BUDGET_MS, async () => {
    state.agent = { ...state.agent, shows };
    await readShown();
    if (shows === 'conversation') pin('#conversation');
  });
}

export async function back() {
  await act('agent.back', '', READ_BUDGET_MS, leaveAgent);
}

// Brings an open ask into view in the conversation it was asked in, where the user asked to see it: an ask of an agent
// the session sent opens that agent's conversation first.
export async function showQuestion(asked) {
  await act('question.show', asked.id, null, async () => {
    if (asked.call && (state.agent?.id !== asked.call || state.agent.shows !== 'conversation')) {
      await enterAgent(asked.call, 'conversation');
      draw();
    }
    if (!asked.call && state.agent) {
      await leaveAgent();
      draw();
    }
    const shown = scroller();
    if (!shown) return;
    const question = shown.querySelector(`[data-question="${asked.id}"]`);
    if (question) question.scrollIntoView({ block: 'nearest' });
  });
}
