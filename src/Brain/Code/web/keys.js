// The window's keys. What is in front of the user takes them first: the image viewer, then the file explorer, whose box
// is modal and takes every key, then the history, then the close confirm, which hold them too; else Alt+C, Alt+W, Alt+G
// and Alt+V pick what the strip shows, Alt+T opens a terminal in the project, Alt+P opens the explorer and Alt+Q quotes
// the selection, and while the running processes are folded out, Esc folds them away. They take keys before the box the
// keys are in, so Enter never sends the words under them. Ctrl+C interrupts the turn of the session in view, as in a
// terminal, unless text is selected, which it then copies. Esc in the composer interrupts too, as in a terminal; it
// keeps the agents running while the stop confirm asks, and elsewhere closes the information panel.
import { state } from '/state.js';
import { viewerKeyed, explorerKeyed, openExplorer } from '/images.js';
import { historyKeyed } from '/past.js';
import { closeKeyed } from '/sessions.js';
import { viewKeyed } from '/views.js';
import { terminalKeyed } from '/executes.js';
import { quote } from '/quoting.js';
import { askInterrupt, foldKeyed, interruptible, isStopping, keepRunning } from '/turns.js';
import { closePanel } from '/navigate.js';

// Listens to the keys of the window.
export function listenToKeys() {
  document.addEventListener('keydown', overlayKeyed, true);
  document.addEventListener('keydown', interruptKeyed);
  document.addEventListener('keydown', escapeKeyed);
}

function overlayKeyed(event) {
  if (state.viewer) {
    viewerKeyed(event);
    return;
  }
  if (state.explorer) {
    event.preventDefault();
    event.stopPropagation();
    explorerKeyed(event);
    return;
  }
  if (state.history) {
    historyKeyed(event);
    return;
  }
  if (state.closing) {
    closeKeyed(event);
    return;
  }
  if (viewKeyed(event) || terminalKeyed(event)) {
    event.preventDefault();
    event.stopPropagation();
    return;
  }
  if (event.altKey && event.code === 'KeyP') {
    event.preventDefault();
    event.stopPropagation();
    openExplorer();
  }
  if (event.altKey && event.code === 'KeyQ' && state.quote) {
    event.preventDefault();
    event.stopPropagation();
    quote();
  }
  if (state.fold !== null) {
    foldKeyed(event);
  }
}

// Whether the user has text selected, in the page or in a box, which Ctrl+C then copies.
function hasSelection() {
  if (window.getSelection().toString() !== '') return true;
  const box = document.activeElement;
  return typeof box?.selectionStart === 'number' && box.selectionStart !== box.selectionEnd;
}

function isCtrlC(event) {
  if (event.altKey || event.shiftKey || event.metaKey) return false;
  return event.ctrlKey && event.key.toLowerCase() === 'c';
}

// Ctrl+C asks to interrupt the turn of the session in view, through the stop confirm when agents it sent run. With
// text selected it copies, as the browser does, and with no turn working it does nothing of its own.
function interruptKeyed(event) {
  if (!isCtrlC(event)) return;
  if (hasSelection()) return;
  const session = interruptible();
  if (!session) return;
  event.preventDefault();
  if (isStopping(session) || state.confirming === session.id) return;
  askInterrupt(session);
}

function inComposer(event) {
  return event.target instanceof Element && event.target.closest('.code-composer') !== null;
}

// Esc keeps the agents running while the stop confirm asks; pressed in the composer while the session works, it asks to
// interrupt the turn; and else it closes the information panel, once no overlay took it.
function escapeKeyed(event) {
  if (event.key !== 'Escape') return;
  const session = interruptible();
  if (session && state.confirming === session.id) {
    event.preventDefault();
    if (!isStopping(session)) keepRunning(session);
    return;
  }
  if (session && inComposer(event)) {
    event.preventDefault();
    if (!isStopping(session)) askInterrupt(session);
    return;
  }
  if (state.page !== 'session' || !state.panel) return;
  event.preventDefault();
  closePanel();
}
