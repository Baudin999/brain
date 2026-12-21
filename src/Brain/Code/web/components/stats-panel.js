// The statistics panel of a session: what using brain cost it, read from the transcripts of the open agent and every
// agent it sent. A session is all of them. The head says how many tokens the session moved and how much of its input
// the cache served; under it the session's totals, then either how the tokens split into what the cache served, what it
// stored, what was new and what the agents wrote (together), or each agent's share of them (apart). The quota, when
// claude reported one, is the share of the usage limit left. No money is shown. Drawn from what the server says.
import { html, nothing, svg } from '/lit-html.js';

// The parts of the tokens an agent read and wrote, in the order the composition bar lays them down.
const PARTS = [
  { id: 'cacheRead', label: 'Served by the cache' },
  { id: 'cacheWrite', label: 'Stored in the cache' },
  { id: 'input', label: 'New input' },
  { id: 'output', label: 'Written' },
];

const TOGETHER_APART = [
  { id: 'together', label: 'Together' },
  { id: 'apart', label: 'Apart' },
];

const WINDOW_NAMES = { five_hour: '5 hours', seven_day: '7 days', seven_day_opus: '7 days, Opus', seven_day_sonnet: '7 days, Sonnet' };

// A count in words that fit a tile: 1.2M, 40k, 812. Under ten of a unit it keeps a decimal.
export function tokens(count) {
  if (count >= 1e6) return `${(count / 1e6).toFixed(digitsFor(count, 1e7))}M`;
  if (count >= 1e3) return `${(count / 1e3).toFixed(digitsFor(count, 1e4))}k`;
  return String(count);
}

// How many decimals a count shows: none from the count that is ten of its unit on.
function digitsFor(count, tenUnits) {
  if (count >= tenUnits) return 0;
  return 1;
}

export function percent(share) {
  return `${Math.round(share * 100)}%`;
}

// A length of time in words that fit a tile: 2h 10m, 4m 10s, 38s.
export function span(ms) {
  const seconds = Math.round(ms / 1000);
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${seconds % 60}s`;
  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}

// How many tokens an agent moved: everything it read and wrote.
function moved(usage) {
  return usage.input + usage.output + usage.cacheWrite + usage.cacheRead;
}

function shortModel(model) {
  return model.replace(/^claude-/, '');
}

function tile(value, label, note) {
  return html`<div class="stats-tile"><span class="stats-value">${value}</span><span class="stats-label">${label}</span>${note ? html`<span class="stats-note">${note}</span>` : nothing}</div>`;
}

function hitTile(usage) {
  if (usage.hitRate === undefined) return tile('none yet', 'Cache hit rate');
  return html`
    <div class="stats-tile stats-hit">
      <span class="stats-value stats-big">${percent(usage.hitRate)}</span>
      <span class="stats-label">Cache hit rate</span>
      <span class="stats-note">${tokens(usage.cacheRead)} of ${tokens(usage.input + usage.cacheWrite + usage.cacheRead)} input read from the cache</span>
    </div>
  `;
}

function totalsView(usage) {
  const compacted = usage.compactions === 1 ? 'Compaction' : 'Compactions';
  return html`
    <div class="stats-tiles">
      ${hitTile(usage)}
      ${tile(tokens(usage.input + usage.cacheWrite + usage.cacheRead), 'Input', `${tokens(usage.input)} new`)}
      ${tile(tokens(usage.output), 'Output')}
      ${tile(tokens(usage.cacheWrite), 'Cache writes')}
      ${tile(tokens(usage.cacheRead), 'Cache reads')}
      ${tile(String(usage.turns), usage.turns === 1 ? 'Turn' : 'Turns', span(usage.turnMs))}
      ${tile(String(usage.compactions), compacted)}
    </div>
  `;
}

// One bar of the parts of an agent's tokens, each as wide as its share of them.
function compositionView(usage) {
  const all = moved(usage);
  if (all === 0) return nothing;
  let at = 0;
  const segments = [];
  for (const part of PARTS) {
    segments.push(svg`<rect class="stats-part" data-part=${part.id} x=${at} y="0" width=${usage[part.id]} height="1"><title>${part.label}: ${tokens(usage[part.id])}</title></rect>`);
    at += usage[part.id];
  }
  const legend = PARTS.map((part) => html`<li data-part=${part.id}><i class="stats-swatch"></i>${part.label} <b>${tokens(usage[part.id])}</b></li>`);
  return html`
    <div class="stats-composition">
      <svg class="stats-bar" viewBox=${`0 0 ${all} 1`} preserveAspectRatio="none" role="img" aria-label="How the session's tokens split">${segments}</svg>
      <ul class="stats-legend">${legend}</ul>
    </div>
  `;
}

// What a row says an agent is: the open agent says so, an agent it sent says what it was sent to do.
function saysOf(agent) {
  if (agent.kind === 'open') return 'the open agent';
  if (agent.detail) return agent.detail;
  return agent.name;
}

// What a row says of the cache: its hit rate, or that it has not read any yet.
function cachedSaid(usage) {
  if (usage.hitRate === undefined) return 'no cache yet';
  return `${percent(usage.hitRate)} cached`;
}

// A part of a whole as a share between 0 and 1, none of an empty whole.
function shareOf(part, whole) {
  if (whole === 0) return 0;
  return part / whole;
}

function agentRowView(agent, most, all) {
  const usage = agent.usage;
  const share = moved(usage);
  const says = saysOf(agent);
  const ofSession = percent(shareOf(share, all));
  const barWidth = shareOf(share, most) * 100;
  const cached = cachedSaid(usage);
  return html`
    <li class="stats-agent" data-kind=${agent.kind}>
      <span class="stats-agent-name"><i class="stats-dot"></i>${agent.name}<span class="stats-agent-detail">${says}</span></span>
      <svg class="stats-share" viewBox="0 0 100 1" preserveAspectRatio="none" role="img" aria-label=${`${ofSession} of the session's tokens`}>
        <rect class="stats-share-fill" x="0" y="0" width=${barWidth} height="1"></rect>
      </svg>
      <span class="stats-agent-figures">
        <b>${tokens(share)}</b>
        <span>${cached}</span>
        <span>${usage.turns} ${usage.turns === 1 ? 'turn' : 'turns'}, ${span(usage.turnMs)}</span>
        ${usage.compactions > 0 ? html`<span>${usage.compactions} compacted</span>` : nothing}
        <span class="stats-model">${agent.models.map(shortModel).join(', ')}</span>
      </span>
    </li>
  `;
}

function agentsView(stats) {
  const all = moved(stats.total);
  const most = Math.max(0, ...stats.agents.map((agent) => moved(agent.usage)));
  return html`<ul class="stats-agents">${stats.agents.map((agent) => agentRowView(agent, most, all))}</ul>`;
}

// When a window of the limit resets: in hours and minutes from now.
function resetsIn(resetsAt, now) {
  const ms = resetsAt * 1000 - now;
  if (ms <= 0) return 'resets now';
  const minutes = Math.ceil(ms / 60000);
  return `resets in ${span(minutes * 60000)}`;
}

function windowView(window, now) {
  const left = Math.max(0, 1 - window.used);
  const name = WINDOW_NAMES[window.name] || window.name.replaceAll('_', ' ');
  return html`
    <li class="stats-window" data-level=${left < 0.1 ? 'low' : 'fine'}>
      <span class="stats-window-name">${name}</span>
      <svg class="stats-gauge" viewBox="0 0 100 1" preserveAspectRatio="none" role="img" aria-label=${`${percent(left)} of the ${name} limit left`}>
        <rect class="stats-gauge-fill" x="0" y="0" width=${left * 100} height="1"></rect>
      </svg>
      <span class="stats-window-left"><b>${percent(left)}</b> left</span>
      <span class="stats-window-resets">${resetsIn(window.resetsAt, now)}</span>
    </li>
  `;
}

// The quota claude last reported, or nothing before it reported one: it is never worked out here.
function quotaView(quota, now) {
  if (!quota) return html`<p class="stats-quota-none">Your usage limit shows after the first turn.</p>`;
  return html`<ul class="stats-quota" aria-label="Usage limit left">${quota.windows.map((window) => windowView(window, now))}</ul>`;
}

// stats is the server's { total, agents, quota }, or null before it was read; totals is 'together' or 'apart', and
// onTotals(totals) saves the choice.
export function statsPanelView(stats, totals, { onTotals }) {
  const switcher = TOGETHER_APART.map((one) => html`<button aria-pressed=${String(totals === one.id)} @click=${() => onTotals(one.id)}>${one.label}</button>`);
  let body = html`<p class="stats-quota-none">Reading the transcripts.</p>`;
  if (stats) {
    body = html`
      ${totalsView(stats.total)}
      ${totals === 'apart' ? agentsView(stats) : compositionView(stats.total)}
      ${quotaView(stats.quota, Date.now())}
    `;
  }
  return html`
    <section class="stats" aria-label="Statistics">
      <header class="stats-head">
        <h2 class="stats-title">Statistics</h2>
        <span class="stats-sub">the open agent and every agent it sent</span>
        <div class="segmented" role="group" aria-label="Statistics shown">${switcher}</div>
      </header>
      ${body}
    </section>
  `;
}
