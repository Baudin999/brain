// Draws the window from the state: the sessions on the side, the page in view beside them, the workspace's frame, the
// information panel and the overlays. Each page is given the state it draws and only the actions it calls.
import { html, render, nothing } from '/lit-html.js';
import { imageViewerPaint } from '/components/image-viewer.js';
import { composerPaint } from '/components/composer.js';
import { quotePlace, quoteView } from '/components/quote.js';
import { sessionListView } from '/components/session-list.js';
import { newSessionView } from '/components/new-session.js';
import { questionsRowView } from '/components/questions-row.js';
import { sessionPage, closeLabel } from '/pages/session.js';
import { stopConfirmView } from '/components/stop-confirm.js';
import { agentPage } from '/pages/agent.js';
import { questionsPage } from '/pages/questions.js';
import { settingsCogView } from '/components/settings-cog.js';
import { historyButtonView, historyView } from '/components/history.js';
import { reloadView } from '/components/reload.js';
import { settingsPage } from '/pages/settings.js';
import { toolPanelView } from '/components/tool-calls.js';
import { viewStripView } from '/components/view-strip.js';
import { workspaceFramesPaint, workspacePaneView } from '/components/workspace-pane.js';
import { state, draw, conversationOf, selectedSession, sessionInView, viewsShown, workspaceShown } from '/state.js';
import { dismissProblem } from '/records.js';
import { awayNow, keepPanes, toEnd } from '/viewport.js';
import { framesWanted, layoutOf, showView, toggleBeside } from '/views.js';
import { askClose, cancelRename, confirmClose, keepOpen, pick, reload, rename, say, start, startRename } from '/sessions.js';
import { askInterrupt, confirmInterrupt, confirmOf, endProcess, fold, folded, isEnding, isStopping, keepRunning } from '/turns.js';
import { answer, dismiss, isAnswering, reply } from '/answers.js';
import { isStarting, openTerminal, runCommands } from '/executes.js';
import { back, openAgent, show, showQuestion } from '/agents.js';
import { closePanel, openCall, setKind, setShows, setTotals, showQuestions, showSettings, toggleStats } from '/navigate.js';
import { closeHistory, leavePast, readPast, showHistory } from '/past.js';
import { explorerView, openExplorer, readThumbs, viewerView } from '/images.js';
import { quote } from '/quoting.js';

// The window's one painter.
export function paint() {
  const host = document.getElementById('app');
  render(page(), host);
  keepPanes();
  composerPaint(host);
  if (state.renaming?.focus) {
    state.renaming.focus = false;
    const field = host.querySelector('.code-session-rename');
    field?.focus();
    field?.select();
  }
  if (awayNow() !== state.away) {
    state.away = !state.away;
    render(page(), host);
  }
  if (state.viewer) imageViewerPaint(state.viewer, host);
  workspaceFramesPaint(host, framesWanted());
  focusCloseConfirm();
  quotePlace(host, state.quote);
  readThumbs();
}

// The close confirm takes focus on its safe answer, Keep, so the keys never reach the composer behind it.
function focusCloseConfirm() {
  if (!state.closing) return;
  if (document.querySelector('.palette :focus')) return;
  document.querySelector('.palette .button:not(.no)')?.focus();
}

// The actions of a question a session asked, wherever it is drawn.
function questionActions() {
  return { answering: isAnswering, onChange: draw, onReply: reply, onDismiss: dismiss };
}

// The actions of a conversation and the agents panel beside it, on a session's page or an agent's.
function conversationActions() {
  return {
    onAgent: openAgent,
    onCall: openCall,
    selected: state.panel?.id ?? null,
    kinds: state.settings,
    shows: state.settings.agents,
    onAnswer: answer,
    answering: isAnswering,
    away: state.away,
    onToEnd: toEnd,
  };
}

// The actions of the commands a session gave, wherever they are drawn.
function commandActions() {
  return { starting: isStarting, onRun: runCommands };
}

function sessionActions() {
  return {
    ...questionActions(),
    ...commandActions(),
    ...conversationActions(),
    onSend: say,
    onClose: askClose,
    onShowQuestion: showQuestion,
    onExplore: openExplorer,
    onInterrupt: askInterrupt,
    stopping: isStopping,
    confirm: confirmOf,
    onConfirm: confirmInterrupt,
    onKeep: keepRunning,
    folded,
    onFold: fold,
    onEndProcess: endProcess,
    ending: isEnding,
    stats: { shown: state.settings.stats, read: state.stats.get(state.selected) ?? null, totals: state.settings.totals },
    onTotals: setTotals,
    onStats: toggleStats,
  };
}

function agentActions() {
  return { ...questionActions(), ...commandActions(), ...conversationActions(), onBack: back, onShow: show };
}

function mainView() {
  if (state.page === 'questions') return questionsPage(state.sessions, state.sent, { ...questionActions(), onPick: pick });
  if (state.page === 'settings') return settingsPage(state.settings, { onChange: setKind, onShows: setShows });
  const session = selectedSession();
  if (!session) {
    return html`<div class="quiet"><h2>No session in view</h2><p>Pick one on the side, or start a new one.</p></div>`;
  }
  const agents = state.sent.get(session.id) || [];
  if (state.agent) {
    const view = state.views.get(state.agent.id) || null;
    return agentPage(session, state.agent, view, conversationOf(state.agent.id), agents, agentActions());
  }
  return sessionPage(session, conversationOf(session.id), agents, sessionActions());
}

// The information panel, on the right of a session's page or an agent's: the call the user clicked, in the conversation
// it was clicked in, and nothing while the user has none open.
function panelView() {
  if (state.page !== 'session') return nothing;
  if (!state.panel) return nothing;
  const events = conversationOf(state.panel.key).events;
  return toolPanelView(events, state.panel.id, { onClose: closePanel }) ?? nothing;
}

// The close confirm: a modal over the window, on its shade. A click on the shade outside the box keeps the session.
function closeConfirmView() {
  if (!state.closing) return nothing;
  const session = state.sessions.find((one) => one.id === state.closing);
  if (!session) return nothing;
  const shown = { question: `Close ${session.agent} in ${session.cwd}?`, work: [], stop: closeLabel(session), keep: 'Keep' };
  const outside = (event) => {
    if (event.target === event.currentTarget) keepOpen();
  };
  return html`
    <div class="palette" @click=${outside}>
      <div class="palette-box">${stopConfirmView(shown, { onStop: () => confirmClose(session), onKeep: keepOpen })}</div>
    </div>
  `;
}

// The window's problem, with its Dismiss, or nothing while it has none.
function problemView() {
  if (!state.problem) return nothing;
  return html`<p class="code-problem" role="status">${state.problem} <button class="link" @click=${dismissProblem}>Dismiss</button></p>`;
}

function page() {
  if (state.closed) {
    return html`<div class="quiet"><h2>This window is closed</h2><p>${state.closed}</p></div>`;
  }
  // The session in view is the current row only while its page is the one in view.
  let current = null;
  if (state.page === 'session') current = state.selected;
  const questionsInView = state.page === 'questions';
  const shown = viewsShown();
  const layout = layoutOf(shown);
  let panel = nothing;
  if (layout !== 'workspace') panel = panelView();
  const beside = layout === 'beside';
  const folder = workspaceShown() ? sessionInView().cwd : null;
  const pane = state.pane === 'git' ? 'Git' : 'Code';
  return html`
    <div class="code" data-panel=${panel === nothing ? 'none' : 'shown'} data-view=${layout}>
      ${viewStripView(shown, state.settings, { onShow: showView, onBeside: toggleBeside, onStats: toggleStats, onTerminal: openTerminal })}
      <nav class="code-side" aria-label="Sessions">
        <header class="pane-head">
          <h1 class="pane-title">Sessions</h1>
          ${reloadView(state.reload, state.reloading, { onReload: reload })}
          ${historyButtonView({ onOpen: showHistory })}
          ${settingsCogView(state.page === 'settings', { onOpen: showSettings })}
        </header>
        ${questionsRowView(state.sessions, questionsInView, { onOpen: showQuestions })}
        ${sessionListView(state.sessions, current, state.renaming, { onPick: pick, onRenameStart: startRename, onRename: rename, onRenameCancel: cancelRename })}
        ${newSessionView(state.agents, state.project, { onStart: start })}
        ${problemView()}
      </nav>
      <main class="code-main" ?data-focus=${beside && state.focus === 'conversation'}>${mainView()}</main>
      ${workspacePaneView(pane, folder, state.workspaces.get(folder) ?? null, beside && state.focus === 'workspace')}
      ${panel}
    </div>
    ${explorerView()}
    ${viewerView()}
    ${closeConfirmView()}
    ${historyView(state.history, state.settings, { onPick: readPast, onBack: leavePast, onClose: closeHistory })}
    ${quoteView(state.quote, quote)}
  `;
}
