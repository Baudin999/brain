// The strip down the window's left edge, the strip of brain's window and its inboxes. For the session in view, one tab
// shows its conversation, one its folder's code and one git; at the far end stand the toggle that shows the
// conversation side by side with the code or git, the toggle that shows its statistics and the button that opens a new
// terminal in the folder. A tab is current while what it shows is in view, both of them side by side, and a toggle
// pressed while it is on. With no session in view the strip is empty. A click does what the tab's key does.
import { html } from '/lit-html.js';

const TABS = [
  { view: 'conversation', label: 'Conversation', key: 'Alt+C' },
  { view: 'code', label: 'Code', key: 'Alt+W' },
  { view: 'git', label: 'Git', key: 'Alt+G' },
];

function tab(each, shown, onShow) {
  return html`
    <button class="tab vertical" aria-current=${String(shown[each.view])} title=${`${each.label}, ${each.key}`} @click=${() => onShow(each.view)}>
      ${each.label}
    </button>
  `;
}

// shown is { conversation, code, git }, what is in view, or null with no session in view; beside says side by side is
// on and stats that the statistics panel shows.
export function viewStripView(shown, { beside, stats }, { onShow, onBeside, onStats, onTerminal }) {
  if (!shown) return html`<nav class="strip" aria-label="Views"></nav>`;
  return html`
    <nav class="strip" aria-label="Views">
      ${TABS.map((each) => tab(each, shown, onShow))}
      <span class="strip-gap"></span>
      <button class="tab vertical" title="New terminal in the project, Alt+T" @click=${onTerminal}>
        Terminal
      </button>
      <button class="tab vertical" aria-pressed=${String(beside)} title="Side by side, Alt+V" @click=${onBeside}>
        Side by side
      </button>
      <button class="tab vertical" aria-pressed=${String(stats)} title="Statistics: tokens, cache and quota" @click=${onStats}>
        Statistics
      </button>
    </nav>
  `;
}
