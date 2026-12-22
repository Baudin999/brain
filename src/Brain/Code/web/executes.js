// The user's runs of the commands a session gave him through brain execute. Only his press of Run starts one: the
// server numbers the run and says the session's folder and the commands, and the window hands them to the workspace of
// that folder, in its frame, as its terminal.open command, which opens a new terminal that runs them. The code shows,
// beside the conversation or in its place, since he asked to run something there. A frame takes a run only once it
// said it is ready, and only at its own origin; a run waits until then. The frame says how the run ended, and the
// window tells the server, which sends a command that failed to the session as his next message.
import { state, draw } from '/state.js';
import { act } from '/records.js';
import { ask, readSessions } from '/server.js';
import { openWorkspace, showView } from '/views.js';
import { workspaceFolderOf, workspaceFrameOf } from '/components/workspace-pane.js';

function runKey(session, executed) {
  return `${session.id} ${executed.id}`;
}

export function isStarting(session, executed) {
  return state.starting.has(runKey(session, executed));
}

// The user's press of Run on the commands a session gave him.
export async function runCommands(session, executed) {
  const key = runKey(session, executed);
  state.starting.add(key);
  draw();
  await act('execute.run', key, null, async () => {
    try {
      const run = await ask('/api/execute/run', { session: session.id, execute: executed.id });
      const ran = { session: session.id, execute: executed.id, run: run.run };
      state.runs.push({ folder: run.folder, command: 'terminal.open', args: { commands: run.commands, ran } });
      await showCode();
      handRuns();
      await readSessions();
    } finally {
      state.starting.delete(key);
    }
  });
}

// Shows the code of the session in view: beside the conversation when they show side by side, else in its tab.
async function showCode() {
  if (state.settings.beside) {
    await openWorkspace();
    return;
  }
  await showView('code');
}

// Hands each waiting run to the frame of its folder once that frame is ready, at the frame's own origin.
function handRuns() {
  const host = document.getElementById('app');
  const waiting = [];
  for (const run of state.runs) {
    const frame = workspaceFrameOf(host, run.folder);
    if (!frame || !state.workspaces.get(run.folder)?.ready) {
      waiting.push(run);
      continue;
    }
    frame.contentWindow.postMessage({ command: run.command, args: run.args }, new URL(frame.dataset.url).origin);
  }
  state.runs = waiting;
}

// A workspace's frame says it is ready for runs, or how one ended, which the server hears.
export function heardRun(event) {
  const host = document.getElementById('app');
  const folder = workspaceFolderOf(host, event);
  if (!folder) return;
  const said = event.data ?? {};
  if (said.workspace === 'ready') {
    const workspace = state.workspaces.get(folder);
    if (workspace) workspace.ready = true;
    handRuns();
    return;
  }
  if (said.workspace !== 'ran') return;
  const ended = { session: said.session, execute: said.execute, run: said.run, at: said.at, exit: said.exit, tail: said.tail };
  act('execute.ran', `${said.session} ${said.execute} ${said.exit}`, null, async () => {
    await ask('/api/execute/ran', ended);
    await readSessions();
  });
}
