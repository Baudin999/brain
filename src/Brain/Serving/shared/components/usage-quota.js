// The quota: the share of each window of the Claude usage limit left, as claude last reported it, with when it resets.
// It is never worked out, so before claude reported one it says when it will show. Only a limit nearly used up takes the
// no color.
import { html } from '/lit-html.js';
import { percent, span } from '/usage.js';

const WINDOW_NAMES = { five_hour: '5 hours', seven_day: '7 days', seven_day_opus: '7 days, Opus', seven_day_sonnet: '7 days, Sonnet' };

// The share left under which a window reads as nearly used up.
const LOW = 0.1;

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
  const level = left < LOW ? 'low' : 'fine';
  return html`
    <li class="usage-quota-window" data-level=${level}>
      <span class="usage-quota-name">${name}</span>
      <svg class="usage-quota-gauge" viewBox="0 0 100 1" preserveAspectRatio="none" role="img" aria-label=${`${percent(left)} of the ${name} limit left`}>
        <rect class="usage-quota-fill" x="0" y="0" width=${left * 100} height="1"></rect>
      </svg>
      <span class="usage-quota-left"><b>${percent(left)}</b> left</span>
      <span class="usage-quota-resets">${resetsIn(window.resetsAt, now)}</span>
    </li>
  `;
}

// quota is the server's { windows }, or null before claude reported one; now is the time in milliseconds.
export function usageQuotaView(quota, now) {
  if (!quota) return html`<p class="usage-quota-none">Your usage limit shows after the first turn.</p>`;
  return html`<ul class="usage-quota" aria-label="Usage limit left">${quota.windows.map((window) => windowView(window, now))}</ul>`;
}
