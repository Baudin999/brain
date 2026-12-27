// The views of the session in view, as the strip down the window's left edge picks them: its conversation, Alt+C, its
// folder's code, Alt+W, and git, Alt+G. The code and git are the two views of the folder's workspace, which its own
// server serves in one frame: the window tells the frame which to draw, and hears when the user moved it from inside.
// Side by side, Alt+V, which the server keeps, shows the conversation with one of those two, and the tabs select which.
// Each gives the keys to what it shows: the workspace's keys work while its frame has the focus, and brain code's while
// the conversation has it; the frame hands brain code these keys. Side by side, the pane with the focus carries the
// focus line. The first time a folder's workspace shows, the server starts it; its frame stays while a session runs in
// the folder. Nothing an agent does switches a tab or opens a file.
import { state, draw, sessionInView, workspaceShown } from '/state.js';
import { act } from '/records.js';
import { ask } from '/server.js';
import { hostCommand } from '/hosted.js';
import { workspaceFrameOf } from '/components/workspace-pane.js';

// The keys of the strip, by the key's place, since Alt can change the letter a layout types: the conversation, the
// code, git, and side by side.
const VIEW_KEYS = { KeyC: 'conversation', KeyW: 'code', KeyG: 'git', KeyV: 'beside' };

// The command that has a workspace draw each of its two views.
const PANE_COMMANDS = { code: 'git.leave', git: 'git.show' };

// Asks the server for the workspace of the folder of the session in view, which starts it the first time, unless its
// frame is open, and has it draw the code or git, whichever the window shows. A workspace that could not start says why
// in its pane, and is asked for again the next time it shows.
export async function openWorkspace() {
  const folder = sessionInView()?.cwd;
  if (!folder) return;
  if (!state.workspaces.get(folder)?.url) await launch(folder);
  if (state.workspaces.get(folder).url) hostCommand(folder, PANE_COMMANDS[state.pane], {});
}

async function launch(folder) {
  state.workspaces.delete(folder);
  draw();
  try {
    const launched = await ask('/api/workspace', { folder });
    state.workspaces.set(folder, { url: launched.url });
  } catch (error) {
    state.workspaces.set(folder, { problem: error.message });
  }
}

// The user's tab: the conversation, or the folder's code or git, which start its workspace the first time; the keys go
// to what it shows.
export async function showView(view) {
  if (!sessionInView()) return;
  await act('view.show', view, null, async () => {
    state.view = view;
    if (view === 'conversation') return;
    state.pane = view;
    await openWorkspace();
  });
  giveKeys(view);
}

// Shows the code of the session in view, for a terminal to open in: beside the conversation when they show side by side,
// where the keys stay, else in its tab.
export async function showCode() {
  if (!state.settings.beside) {
    await showView('code');
    return;
  }
  state.pane = 'code';
  await openWorkspace();
}

// The user moved the workspace of folder to its screen named screen, or back to the code with null, from inside its
// frame, as with Ctrl+G or by opening a file from git: the tabs follow.
export function workspaceMoved(folder, screen) {
  if (sessionInView()?.cwd !== folder) return;
  state.pane = screen === 'git' ? 'git' : 'code';
  if (state.view !== 'conversation') state.view = state.pane;
  draw();
}

// The user's toggle: the conversation with the code or git side by side, or the tab's alone, which the server keeps.
export async function toggleBeside() {
  if (!sessionInView()) return;
  const beside = !state.settings.beside;
  await act('view.beside', String(beside), null, async () => {
    state.settings = await ask('/api/settings', { ...state.settings, beside });
    if (beside) await openWorkspace();
  });
}

// Puts the keys in what view shows: the composer of the conversation, or the frame of the workspace.
function giveKeys(view) {
  const host = document.getElementById('app');
  if (view !== 'conversation') {
    workspaceFrameOf(host, sessionInView()?.cwd)?.focus();
    return;
  }
  host.querySelector('.code-composer textarea')?.focus();
}

// Where the keys went: into a workspace's frame, or anywhere of brain code's own. Side by side it draws the focus line.
export function focusMoved() {
  let focus = 'conversation';
  if (document.activeElement instanceof HTMLIFrameElement) focus = 'workspace';
  if (focus === state.focus) return;
  state.focus = focus;
  draw();
}

// The place of the key of an event with Alt and no other modifier, as the window's Alt keys are picked, else null.
export function altKeyOf(event) {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return null;
  return event.code;
}

// A key the strip takes: Alt+C, Alt+W, Alt+G or Alt+V with no other modifier, with a session in view; true when it took
// it.
export function viewKeyed(event) {
  const view = VIEW_KEYS[altKeyOf(event)];
  if (!view || !sessionInView()) return false;
  if (view === 'beside') {
    toggleBeside();
    return true;
  }
  showView(view);
  return true;
}

// The workspace of folder ended, and starts again the next time it shows.
export function workspaceEnded(folder) {
  state.workspaces.set(folder, { problem: 'The workspace’s server stopped. Alt+W or Alt+G starts it again.' });
  draw();
}

// A frame for each folder whose workspace opened, and that of the session in view shows while its code or git does.
export function framesWanted() {
  const shownFolder = workspaceShown() ? sessionInView().cwd : null;
  const frames = [];
  for (const [folder, workspace] of state.workspaces) {
    if (!workspace.url) continue;
    frames.push({ folder, url: workspace.url, shown: folder === shownFolder });
  }
  return frames;
}

// What the window's columns show: 'conversation', 'workspace', its code or git alone, or 'beside', the conversation
// with one of them.
export function layoutOf(shown) {
  if (!shown || (!shown.code && !shown.git)) return 'conversation';
  if (shown.conversation) return 'beside';
  return 'workspace';
}
