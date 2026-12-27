// What a workspace's frame says to its host, brain code's window, heard in one place: a key of the strip it holds no
// binding for, that its workspace ended, that it is ready for commands, that the user moved it to git or back to the
// code, and how a run ended or that the user closed its terminal first. Only a frame's own message at its own origin is
// heard.
import { viewKeyed, workspaceEnded, workspaceMoved } from '/views.js';
import { frameReady } from '/hosted.js';
import { runEnded, runStopped, terminalKeyed } from '/executes.js';
import { workspaceFolderOf } from '/components/workspace-pane.js';

// A key the frame holds no binding for: the strip takes it, else it opens a terminal.
function frameKeyed(said) {
  if (viewKeyed(said)) return;
  terminalKeyed(said);
}

export function heardFrame(event) {
  const folder = workspaceFolderOf(document.getElementById('app'), event);
  if (!folder) return;
  const said = event.data ?? {};
  if (said.workspace === 'key') frameKeyed(said);
  if (said.workspace === 'ended') workspaceEnded(folder);
  if (said.workspace === 'ready') frameReady(folder);
  if (said.workspace === 'screen') workspaceMoved(folder, said.screen);
  if (said.workspace === 'ran') runEnded(said);
  if (said.workspace === 'stopped') runStopped(said);
}
