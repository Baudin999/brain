// The statistics panel of a session: what using brain cost it, read from the transcripts of the open agent and every
// agent it sent. A session is all of them. Under its head the session's totals, then either how the tokens split into
// what the cache served, what it stored, what was new and what the agents wrote (together), or each agent's share of
// them (apart), and last the quota. The panel is an overlay the Statistics control of the view strip opens and closes:
// it floats over the top of the session's conversation, within its column, so neither the composer nor the workspace
// is ever under it. Each part is a usage component of the shared stylebook, which brain's window draws
// its overviews with too. No money is shown. Drawn from what the server says.
import { html } from '/lit-html.js';
import { usageBarView } from '/components/usage-bar.js';
import { usageQuotaView } from '/components/usage-quota.js';
import { usageRowsView } from '/components/usage-rows.js';
import { usageTotalsView } from '/components/usage-totals.js';

const TOGETHER_APART = [
  { id: 'together', label: 'Together' },
  { id: 'apart', label: 'Apart' },
];

// What a row says an agent is: the open agent says so, an agent it sent says what it was sent to do.
function saysOf(agent) {
  if (agent.kind === 'open') return 'the open agent';
  if (agent.detail) return agent.detail;
  return agent.name;
}

function agentsView(stats) {
  const rows = stats.agents.map((agent) => ({ name: agent.name, kind: agent.kind, detail: saysOf(agent), models: agent.models, usage: agent.usage }));
  return usageRowsView(rows, stats.total);
}

// stats is the server's { total, agents, quota }, or null before it was read; totals is 'together' or 'apart', and
// onTotals(totals) saves the choice and onClose() closes the panel.
export function statsPanelView(stats, totals, { onTotals, onClose }) {
  const switcher = TOGETHER_APART.map((one) => html`<button aria-pressed=${String(totals === one.id)} @click=${() => onTotals(one.id)}>${one.label}</button>`);
  let body = html`<p class="stats-reading">Reading the transcripts.</p>`;
  if (stats) {
    body = html`
      <div class="stats-body">
        ${usageTotalsView(stats.total)}
        ${totals === 'apart' ? agentsView(stats) : usageBarView(stats.total)}
        ${usageQuotaView(stats.quota, Date.now())}
      </div>
    `;
  }
  return html`
    <section class="stats" aria-label="Statistics">
      <header class="stats-head">
        <h2 class="stats-title">Statistics</h2>
        <span class="stats-sub">the open agent and every agent it sent</span>
        <div class="segmented" role="group" aria-label="Statistics shown">${switcher}</div>
        <button class="icon stats-close" type="button" title="Close the statistics" aria-label="Close the statistics" @click=${onClose}>×</button>
      </header>
      ${body}
    </section>
  `;
}
