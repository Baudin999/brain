// The open questions of a session, in one place that never scrolls away: a line over the composer for each ask that
// waits for the user, its first question's first line, how many it holds, and whether the agent waits. A click shows
// the ask where it stands in the conversation, since the user asked to see it there. An ask of an agent the session
// sent is labelled with that agent, and a click shows it in the agent's view.
import { html, nothing } from '/lit-html.js';
import { openQuestions } from '/session-state.js';
import { kindLabel } from '/components/agent-row.js';

// The first line of an ask's first question, without its markdown marks. A mark is a backtick, a run of asterisks, a
// heading or quote sign opening the line, or an underscore at the edge of a word; the underscore of file_path stays.
function headline(asked) {
  const text = asked.questions[0].text || '';
  const line = text.split('\n')[0];
  return line
    .replace(/^\s*(#+|>)\s*/, '')
    .replace(/[*`]/g, '')
    .replace(/(^|\W)_+|_+(?=\W|$)/g, '$1')
    .trim();
}

function countOf(asked) {
  if (asked.questions.length === 1) return '';
  return `${asked.questions.length} questions`;
}

function waitOf(asked) {
  if (asked.wait) return 'the agent waits';
  return 'at your leisure';
}

// The agent that asked, as its kind and what it was sent to do, or nothing for the session's own agent.
export function askerOf(asked, agents) {
  if (!asked.call) return nothing;
  const sent = agents.find((one) => one.tool === asked.call);
  if (!sent) return html`<span class="code-open-question-meta">an agent</span>`;
  return html`<span class="code-open-question-meta">${kindLabel(sent)}: ${sent.description}</span>`;
}

function askRow(asked, agents, onShow) {
  return html`
    <li>
      <button class="row compact code-open-question" @click=${() => onShow(asked)}>
        ${askerOf(asked, agents)}
        <span class="code-open-question-text">${headline(asked)}</span>
        <span class="code-open-question-meta">${countOf(asked)}</span>
        <span class="code-open-question-meta">${waitOf(asked)}</span>
      </button>
    </li>
  `;
}

export function openQuestionsView(session, agents, { onShow }) {
  const asks = openQuestions(session);
  if (asks.length === 0) return nothing;
  return html`
    <section class="code-open-questions" aria-label="Open questions">
      <h2 class="code-open-questions-title">Open questions</h2>
      <ul class="code-open-questions-list">${asks.map((asked) => askRow(asked, agents, onShow))}</ul>
    </section>
  `;
}
