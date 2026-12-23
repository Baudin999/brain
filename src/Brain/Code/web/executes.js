// The user's runs of the commands a session gave him through brain execute. Only his press of Run starts one: the
// server numbers the run and says the session's folder and the commands, and the window hands them to the workspace of
// that folder, in its frame, as its terminal.open command, which opens a new terminal that runs them. The code shows,
// beside the conversation or in its place, since he asked to run something there. A frame takes a run only once it
// said it is ready, and only at its own origin; a run waits until then. The frame says how the run ended, or that he
// closed its terminal first, through frames.js, and the window tells the server, which sends a run that did not succeed
// to the session as his next message.
import { state, draw, sessionInView } from '/state.js';
import { act } from '/records.js';
import { ask, readSessions } from '/server.js';
import { altKeyOf, openWorkspace, showView } from '/views.js';
import { workspaceFrameOf } from '/components/workspace-pane.js';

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

// The user's press of Terminal: a new plain shell in the workspace of the session's folder, which shows.
export async function openTerminal() {
  const folder = sessionInView()?.cwd;
  if (!folder) return;
  state.runs.push({ folder, command: 'terminal.open', args: {} });
  await showCode();
  handRuns();
}

// Alt+T opens a terminal, as the Terminal button does; true when the key was it, with a session in view.
export function terminalKeyed(event) {
  if (altKeyOf(event) !== 'KeyT' || !sessionInView()) return false;
  openTerminal();
  return true;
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

// The frame of folder is ready for runs: each that waits for it is handed to it.
export function frameReady(folder) {
  const workspace = state.workspaces.get(folder);
  if (workspace) workspace.ready = true;
  handRuns();
}

// A frame says how a run ended, which the server hears; the end of a run no longer heard changes nothing there.
export function runEnded(said) {
  const ended = { session: said.session, execute: said.execute, run: said.run, at: said.at, exit: said.exit, tail: said.tail };
  act('execute.ran', `${said.session} ${said.execute} ${said.exit}`, null, async () => {
    await ask('/api/execute/ran', ended);
    await readSessions();
  });
}

// A frame says the user closed a run's terminal before the commands ended, which the server hears; the agent hears
// nothing.
export function runStopped(said) {
  const stopped = { session: said.session, execute: said.execute, run: said.run };
  act('execute.stopped', `${said.session} ${said.execute}`, null, async () => {
    await ask('/api/execute/stopped', stopped);
    await readSessions();
  });
}
