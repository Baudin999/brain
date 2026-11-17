// The views of the session in view, as the strip down the window's left edge picks them: its conversation, Alt+C, its
// folder's code, Alt+W, the workspace its own server serves in a frame, and the two side by side, Alt+V, which the server
// keeps. Each gives the keys to what it shows: the workspace's keys work while its frame has the focus, and brain code's
// while the conversation has it; the frame hands brain code these three keys. Side by side, the pane with the focus
// carries the focus line. The first time a folder's workspace shows, the server starts it; its frame stays while a
// session runs in the folder. Nothing an agent does switches a tab or opens a file.
import { state, draw, sessionInView, viewsShown } from '/state.js';
import { act } from '/records.js';
import { ask } from '/server.js';
import { workspaceFolderOf, workspaceFrameOf } from '/components/workspace-pane.js';

// The keys of the strip, by the key's place, since Alt can change the letter a layout types: the conversation, the
// code, and side by side.
const VIEW_KEYS = { KeyC: 'conversation', KeyW: 'code', KeyV: 'beside' };

// Asks the server for the workspace of the folder of the session in view, which starts it the first time, unless its
// frame is open. A workspace that could not start says why in its pane, and is asked for again the next time it shows.
export async function openWorkspace() {
  const folder = sessionInView()?.cwd;
  if (!folder) return;
  if (state.workspaces.get(folder)?.url) return;
  state.workspaces.delete(folder);
  draw();
  try {
    const launched = await ask('/api/workspace', { folder });
    state.workspaces.set(folder, { url: launched.url });
  } catch (error) {
    state.workspaces.set(folder, { problem: error.message });
  }
}

// The user's tab: the conversation, or the folder's code, which starts its workspace the first time; the keys go to
// what it shows.
export async function showView(view) {
  if (!sessionInView()) return;
  await act('view.show', view, null, async () => {
    state.view = view;
    if (view === 'code') await openWorkspace();
  });
  giveKeys(view);
}

// The user's toggle: the conversation and the code side by side, or the tab's alone, which the server keeps.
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
  if (view === 'code') {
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

// A key the strip takes: Alt+C, Alt+W or Alt+V with no other modifier, with a session in view; true when it took it.
export function viewKeyed(event) {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return false;
  const view = VIEW_KEYS[event.code];
  if (!view || !sessionInView()) return false;
  if (view === 'beside') {
    toggleBeside();
    return true;
  }
  showView(view);
  return true;
}

// A workspace's frame says something: a key of the strip it holds no binding for, or that its workspace ended, which
// then starts again the next time it shows.
export function heardFrame(event) {
  const host = document.getElementById('app');
  const folder = workspaceFolderOf(host, event);
  if (!folder) return;
  const said = event.data ?? {};
  if (said.workspace === 'key') {
    viewKeyed(said);
    return;
  }
  if (said.workspace !== 'ended') return;
  state.workspaces.set(folder, { problem: 'The workspace’s server stopped. Alt+W starts it again.' });
  draw();
}

// A frame for each folder whose workspace opened, and that of the session in view shows while its code does.
export function framesWanted() {
  const shownFolder = viewsShown()?.code ? sessionInView().cwd : null;
  const frames = [];
  for (const [folder, workspace] of state.workspaces) {
    if (!workspace.url) continue;
    frames.push({ folder, url: workspace.url, shown: folder === shownFolder });
  }
  return frames;
}

// What the window's columns show: 'conversation', 'code' or 'beside'.
export function layoutOf(shown) {
  if (shown?.conversation && shown.code) return 'beside';
  if (shown?.code) return 'code';
  return 'conversation';
}
