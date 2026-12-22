// The commands: what an agent gives the user to run through brain execute, drawn in brain code's window where it was
// given, and in its states in the Stylebook. Each command shows as the line bash runs, in order. Nothing runs until the
// user presses Run, which runs them one at a time in a new terminal of the project and stops at the first that fails;
// he may run them again. Open, they never ran; starting, his click is on its way; running, the terminal runs them;
// succeeded, every one exited 0; failed, one exited otherwise or ended the chain before the last, and the agent was
// told which and how; stopped, he closed the terminal before they ended, and the agent was told nothing.
//
// The commands are the server's shape of them: { id, commands, state, runs, last: { at, exit } }.
import { html } from '/lit-html.js';

function noteOf(executed) {
  if (executed.state === 'running') return 'They run in a terminal of the project.';
  if (executed.state === 'succeeded') return 'Every command succeeded.';
  if (executed.state === 'stopped') return 'You closed their terminal before they ended.';
  if (executed.state === 'failed') return failedNote(executed);
  return 'Nothing runs until you press Run: one at a time, in a new terminal of the project, stopping at the first that fails.';
}

function failedNote({ last, commands }) {
  let ended = `Command ${last.at} failed with exit code ${last.exit}.`;
  if (last.exit === 0) ended = `Command ${last.at} ended them with exit code 0.`;
  let after = '';
  if (last.at < commands.length) after = ' The commands after it did not run.';
  return `${ended}${after} The agent has its output.`;
}

function runLabel(executed) {
  if (executed.runs > 0) return 'Run again';
  return 'Run';
}

export function commandsView(executed, { starting, onRun }) {
  let state = executed.state;
  if (starting) state = 'starting';
  return html`
    <section class="commands" data-state=${state} data-commands=${executed.id}>
      <div class="commands-head">Commands to run</div>
      <ol class="commands-list">
        ${executed.commands.map((command) => html`<li><pre class="commands-line"><code>${command}</code></pre></li>`)}
      </ol>
      <div class="commands-foot">
        <button class="button yes" ?disabled=${starting} @click=${() => onRun(executed)}>${runLabel(executed)}</button>
        <p class="commands-note">${noteOf(executed)}</p>
      </div>
    </section>
  `;
}
