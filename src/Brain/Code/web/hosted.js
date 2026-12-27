// The commands brain code's window has a folder's workspace execute, as opening a terminal or showing git. The window
// reaches the workspace only through its frame: it posts the command to the frame, at the frame's own origin, and only
// once the frame said it is ready; a command waits until then, and commands go in the order they were given.
import { state } from '/state.js';
import { workspaceFrameOf } from '/components/workspace-pane.js';

// Has the workspace of folder execute a command, now or once its frame is ready.
export function hostCommand(folder, command, args) {
  state.waiting.push({ folder, command, args });
  handCommands();
}

// Hands each waiting command to the frame of its folder when that frame is ready.
function handCommands() {
  const host = document.getElementById('app');
  const waiting = [];
  for (const given of state.waiting) {
    const frame = workspaceFrameOf(host, given.folder);
    if (!frame || !state.workspaces.get(given.folder)?.ready) {
      waiting.push(given);
      continue;
    }
    frame.contentWindow.postMessage({ command: given.command, args: given.args }, new URL(frame.dataset.url).origin);
  }
  state.waiting = waiting;
}

// The frame of folder is ready: each command that waits for it is handed to it.
export function frameReady(folder) {
  const workspace = state.workspaces.get(folder);
  if (workspace) workspace.ready = true;
  handCommands();
}
