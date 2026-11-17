// The window's records and its problem. Each action and each read is timed as a record, sent to the server for the log
// of perf/code, on this machine only. A failure is said as the window's problem, naming the work it is about: it stays
// until the user clicks it away with Dismiss or the same work succeeds, so an error is not wiped by another click before
// it is read.
import { state, draw } from '/state.js';

// The budget of a read the user waits on, in milliseconds.
export const READ_BUDGET_MS = 100;

const unsent = [];

function record(name, args, ms, outcome, budget) {
  unsent.push({ at: Date.now(), name, args, source: 'window', ms: Math.round(ms * 10) / 10, outcome, budget, over: budget !== null && ms > budget });
}

// Times work as the record name; a failure is said through said, the window's problem unless it names another place.
export async function timed(name, args, budget, work, said = sayProblem) {
  const started = performance.now();
  let outcome = 'ok';
  try {
    const result = await work();
    if (state.problemOf === name) {
      state.problem = null;
      state.problemOf = null;
    }
    return result;
  } catch (error) {
    outcome = 'failed';
    said(error.message, name);
    return null;
  } finally {
    draw();
    record(name, args, performance.now() - started, outcome, budget);
  }
}

// The window's problem, naming the work it is about: the same work succeeding answers it.
function sayProblem(message, name) {
  state.problem = message;
  state.problemOf = name;
}

export function dismissProblem() {
  state.problem = null;
  state.problemOf = null;
  draw();
}

// A user's action, timed.
export function act(name, args, budget, work) {
  return timed(name, args, budget, work);
}

// Sends the records not sent yet; last says the window is going.
export function sendRecords(last) {
  windowSendRecords(unsent, last);
}
