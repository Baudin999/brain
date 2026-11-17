// The questions page: every question that waits for the user, across all sessions, the oldest session first, each
// under a line naming its session as its row in the list does, which opens that session. He answers each here as he
// would in its session.
import { html, nothing } from '/lit-html.js';
import { openQuestions } from '/session-state.js';
import { sessionQuestionView } from '/components/session-question.js';
import { askerOf } from '/components/open-questions.js';

function folderName(cwd) {
  const parts = cwd.split('/').filter((part) => part.length > 0);
  if (parts.length === 0) return cwd;
  return parts[parts.length - 1];
}

// The session's name, as its row in the list is headed; a session with no title is told by its agent and folder.
function headOf(session) {
  if (session.title) return session.title;
  return `${session.agent} in ${folderName(session.cwd)}`;
}

function askedView(session, agents, asked, actions) {
  return html`
    <div class="code-asked">
      <button class="link code-asked-session" title=${session.cwd} @click=${() => actions.onPick(session.id)}>${headOf(session)}</button>
      ${askerOf(asked, agents)}
      ${sessionQuestionView(session, asked, actions)}
    </div>
  `;
}

// sent holds the agents each session sent, by the session's id, to name the agent that asked.
export function questionsPage(sessions, sent, actions) {
  const waiting = [];
  for (const session of sessions) {
    for (const asked of openQuestions(session)) {
      waiting.push(askedView(session, sent.get(session.id) || [], asked, actions));
    }
  }
  let none = nothing;
  if (waiting.length === 0) none = html`<p class="code-none">No question waits for you.</p>`;
  return html`
    <header class="pane-head code-head">
      <h1 class="pane-title">Open questions</h1>
    </header>
    <section class="code-scroll" aria-label="Open questions">
      <div class="code-events">${waiting}</div>
      ${none}
    </section>
  `;
}
