// The session list: every session of the window on the side, the one in view current. Each row names its agent, the
// folder it runs in, what it is doing: it asks the user's permission or a question, is answering, has ended, or waits
// for the user's words, and how many of the agents it sent still run, so a new agent marks its session without taking
// the user's view. A single click only picks a row, however it lands. Each row is headed by the session's name, the
// title /rename gives it, or else the first words of the user's first prompt, or else its folder, and a hover shows the
// prompt whole. A double-click on a row that was already current at its first click, or F2 on any row, opens a field to
// rename it: Enter applies, Escape cancels, and a name that breaks the rule stays in the field with its reason.
import { html, nothing } from '/lit-html.js';
import { headOf, sessionState } from '/session-state.js';

const NAME_LENGTH = 60;
const STATE_WORDS = { ended: 'ended', asking: 'asks you', working: 'working', waiting: 'waiting' };

// How many of the agents a session sent still run, in words, or nothing when none does.
function agentsView(session) {
  if (session.agents === 0) return nothing;
  let words = `${session.agents} agents running`;
  if (session.agents === 1) words = '1 agent running';
  return html`<span class="code-session-agents">${words}</span>`;
}

// Why a name is refused, or null when it is fine: it holds only letters, digits and dashes, at most 60 of them, and no
// other session of the window carries it, whatever the case. The server checks the same rule.
export function nameProblem(name, session, sessions) {
  const trimmed = name.trim();
  if (trimmed.length === 0) return 'a name is empty';
  if (!/^[A-Za-z0-9-]+$/.test(trimmed)) return 'a name holds only letters, digits and dashes';
  if (trimmed.length > NAME_LENGTH) return `a name is at most ${NAME_LENGTH} characters`;
  const taken = sessions.some((one) => one.id !== session.id && one.name?.toLowerCase() === trimmed.toLowerCase());
  if (taken) return `another session is named ${trimmed}`;
  return null;
}

function renameKeyed(event, session, handlers) {
  if (event.key === 'Enter') {
    event.preventDefault();
    handlers.onRename(session, event.target.value);
  }
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    handlers.onRenameCancel();
  }
}

function renameRow(session, renaming, handlers) {
  return html`
    <li>
      <div class="row code-session code-session-renaming">
        <input class="field mono code-session-rename" aria-label="Name of the session" aria-invalid=${renaming.problem ? 'true' : 'false'}
          .value=${session.name ?? ''} @keydown=${(event) => renameKeyed(event, session, handlers)} @blur=${handlers.onRenameCancel}>
        ${renaming.problem ? html`<span class="code-session-problem" role="alert">${renaming.problem}</span>` : nothing}
      </div>
    </li>
  `;
}

function renameStarted(event, session, handlers) {
  if (event.key === 'F2') {
    handlers.onRenameStart(session.id);
  }
}

// The row whose first click of a double-click landed while it was already current, or null. A click on a row not yet
// current only selects it, and the second click of that same gesture selects nothing more: pick answers late, so a
// second click on the spot is a hurried click, not a request to rename.
let armed = null;

// A click picks the row. Only the browser's second click of a double-click on a row that was current at the first
// opens the name.
function clicked(event, session, current, handlers) {
  if (event.detail === 2) {
    if (armed === session.id) handlers.onRenameStart(session.id);
    return;
  }
  armed = null;
  if (current) armed = session.id;
  handlers.onPick(session.id);
}

// The row's head: the session's title, or else the folder it runs in, never its agent.
function titleView(session) {
  return html`<span class="code-session-title">${headOf(session)}</span>`;
}

function sessionRow(session, current, handlers) {
  const state = sessionState(session);
  return html`
    <li>
      <button class="row code-session" aria-current=${current ? 'true' : 'false'} title=${session.prompt ?? nothing}
        @click=${(event) => clicked(event, session, current, handlers)}
        @keydown=${(event) => renameStarted(event, session, handlers)}>
        ${titleView(session)}
        <span class="code-session-agent">${session.agent}</span>
        <span class="code-session-state" data-state=${state}>${STATE_WORDS[state]}</span>
        <span class="code-session-folder">${session.cwd}</span>
        ${agentsView(session)}
      </button>
    </li>
  `;
}

function rowOf(session, selected, renaming, handlers) {
  if (renaming?.id === session.id) return renameRow(session, renaming, handlers);
  return sessionRow(session, session.id === selected, handlers);
}

export function sessionListView(sessions, selected, renaming, handlers) {
  if (sessions.length === 0) {
    return html`<p class="code-none">No session yet. Start one below.</p>`;
  }
  return html`<ul class="code-sessions">${sessions.map((session) => rowOf(session, selected, renaming, handlers))}</ul>`;
}
