// The panes that scroll on their own: the conversation, the agents beside it and an agent's view of what happened. Each
// is stuck to its end or it is not, as the user left it by his last scroll; a stuck pane follows its end whenever its
// content grows or its own height shrinks, and one he scrolled away from never moves. A state change only draws: a pane
// scrolls to its newest content only when it was at its end, as a terminal does, or when an action pins it there.
import { state, draw } from '/state.js';

const PANES = '#conversation, .code-agents, #agent-view';
// How near its end, in pixels, a conversation counts as at its end.
const AT_END_PX = 48;

const stuck = new WeakMap();
const tops = new WeakMap();
const paneOf = new WeakMap();
// The panes, by selector, that scroll to their end in the next draw, and keep to it from then on.
const pins = new Set();
const growth = new ResizeObserver((entries) => {
  for (const entry of entries) {
    const pane = paneOf.get(entry.target);
    if (stuckTo(pane)) pane.scrollTop = pane.scrollHeight;
  }
});

// Whether a pane is stuck to its end. A pane the user never scrolled is stuck: the conversation and the agents run
// downward in time and open at their end. An agent's view opens at its start, so it is stuck only while it fits.
function stuckTo(pane) {
  if (!stuck.has(pane)) stuck.set(pane, !pane.matches('#agent-view') || atEndOf(pane));
  return stuck.get(pane);
}

// Whether a scroller is within reach of its end; one not drawn is.
function atEndOf(shown) {
  if (!shown) return true;
  return shown.scrollHeight - shown.scrollTop - shown.clientHeight < AT_END_PX;
}

// The scroller the user reads the conversation or the agent's view in; null when none is drawn.
export function scroller() {
  return document.querySelector('#conversation, #agent-view');
}

// Whether the scroller in view is away from its end; a view with none is not.
export function awayNow() {
  const shown = scroller();
  if (!shown) return false;
  return !stuckTo(shown);
}

// The user pressed the button to the end: the one place the viewport moves on purpose.
export function toEnd() {
  const shown = scroller();
  if (!shown) return;
  stuck.set(shown, true);
  shown.scrollTop = shown.scrollHeight;
}

// The user scrolled a pane: it is stuck to its end or not, and the button to the end of the one in view shows or hides.
export function scrolled(event) {
  const pane = event.target;
  if (!pane.matches?.(PANES)) return;
  // Content growing never lowers scrollTop, and a scroll event may come a frame after the scroll that made it: only a
  // pane moved up comes unstuck, and one that reached its end sticks.
  const before = tops.get(pane) ?? 0;
  tops.set(pane, pane.scrollTop);
  if (atEndOf(pane)) stuck.set(pane, true);
  else if (pane.scrollTop < before) stuck.set(pane, false);
  if (awayNow() !== state.away) draw();
}

// Asks the next draw to scroll the pane selector names to its end, and to keep it there.
export function pin(selector) {
  pins.add(selector);
}

// After a draw: pins the panes asked for to their end, now that the draw holds their new content, and watches each
// drawn pane and what it holds, so what grows in it, or a shrinking of the pane, scrolls a stuck one on.
export function keepPanes() {
  for (const selector of pins) {
    const pane = document.querySelector(selector);
    if (!pane) continue;
    stuck.set(pane, true);
    pane.scrollTop = pane.scrollHeight;
  }
  pins.clear();
  for (const pane of document.querySelectorAll(PANES)) {
    for (const part of [pane, ...pane.children]) {
      paneOf.set(part, pane);
      growth.observe(part);
    }
  }
}
