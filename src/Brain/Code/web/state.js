// The window's global state: what the server says and what the user looks at. A page draws from it and never changes
// it; an action changes it and draws, through draw(), which paints with the one painter the window gives at its start.
// What the state says of the session in view, the reads every part asks alike, is here too.

export const state = {
  closed: null,
  // The folder of the window's project, which every session of the window runs in.
  project: '',
  sessions: [],
  agents: [],
  selected: null,
  // The agents each session sent, by the session's id, in the order it sent them.
  sent: new Map(),
  // The agent open in place of the session, { id, name, shows }, by the id of the call that sent it, or null; shows is
  // 'happened', the view of its kind, or 'conversation'.
  agent: null,
  // The view of each open agent, as the server read it, by the id of the call that sent it.
  views: new Map(),
  // The statistics of each session, as the server read them, by the session's id; only read while the panel shows.
  stats: new Map(),
  // Whether the conversation in view is away from its end, which shows its button to the end.
  away: false,
  // Each conversation's events read so far, by its key: a session's id, or the id of the call that sent an agent.
  conversations: new Map(),
  // The session whose name the user is writing in its row, { id, problem, focus }, or null; focus asks the next draw to
  // put the cursor in the field.
  renaming: null,
  // The page in view: a session's, the page of every open question, or the settings.
  page: 'session',
  // Which kinds of the second flow the conversation draws, how the agents panel draws, and whether the conversation and
  // the workspace show side by side, whether the statistics panel shows and whether it sums the session, 'together', or
  // breaks it up by agent, 'apart', as the server keeps them.
  settings: { tools: true, brain: true, agents: 'flow', beside: false, stats: false, totals: 'together' },
  // The tab in view while the two are not side by side: 'conversation', or 'code' or 'git', the two views the workspace
  // of the session's folder draws in its frame.
  view: 'conversation',
  // Which of the workspace's two views its frame draws, 'code' or 'git': what stands beside the conversation.
  pane: 'code',
  // The workspace of each folder that showed one, by the folder: { url } its frame opens on, with ready once its frame
  // said it takes runs, or { problem }.
  workspaces: new Map(),
  // The commands that wait for their folder's frame to be ready: each { folder, command, args }.
  waiting: [],
  // The commands whose run the user started and the server has not numbered yet, each as its session's id and its own.
  starting: new Set(),
  // Where the keys are: 'conversation', brain code's own, or 'workspace', the frame of the workspace in view.
  focus: 'conversation',
  // The selected text the Quote button offers to put in the composer, { text, top, left }, or null.
  quote: null,
  // The tool call the information panel shows, { key, id }: the key of the conversation it is in and the call's id, or
  // null. Only the user's click sets it.
  panel: null,
  // The permission requests and the questions whose answer is on its way, each as its session's id and its own.
  answering: new Set(),
  // The sessions whose turn the user interrupted, until the server says the turn ended.
  stopping: new Set(),
  // The session whose interrupt waits for the user's word, since it would stop the agents it sent, or null.
  confirming: null,
  // The id of the session whose close waits for the user's word.
  closing: null,
  // The session whose running processes are folded out over its conversation, or null.
  fold: null,
  // The processes whose stop is on its way, each as its session's id and its pid.
  ending: new Set(),
  viewer: null,
  // The history modal over the window, { folder, sessions, open, problem }, or null while it is closed. sessions is the
  // open agent's past sessions in the folder, null until read; open is the one being read, { id, title, conversation }.
  history: null,
  // The file explorer over the window, with why its last read failed, or null while it is closed.
  explorer: null,
  explorerProblem: null,
  problem: null,
  // The action whose failure the problem says, or null when no action's success answers it.
  problemOf: null,
  // What a reload onto a newer build waits for, as the server says: null until one is published, 'running' while a
  // session runs, and 'ready' once none does; and whether the user's reload is on its way.
  reload: null,
  reloading: false,
  // The session the window showed before a reload, which this window opens in view, or null.
  opened: null,
};

let painter = () => {};

// Gives the one painter draw() paints with.
export function paintWith(paint) {
  painter = paint;
}

// Draws the window from the state as it is now.
export function draw() {
  painter();
}

export function conversationOf(key) {
  if (!state.conversations.has(key)) state.conversations.set(key, { events: [], found: false, generation: null, live: null, queued: [] });
  return state.conversations.get(key);
}

// The selected session, whatever page is in view, or null.
export function selectedSession() {
  return state.sessions.find((one) => one.id === state.selected) ?? null;
}

// The session in view on its own page, or null.
export function sessionInView() {
  if (state.page !== 'session') return null;
  return selectedSession();
}

// What shows of the session in view, { conversation, code, git }, or null with none in view: side by side the
// conversation and one of the workspace's two views, else the tab's.
export function viewsShown() {
  if (!sessionInView()) return null;
  const { view, pane } = state;
  if (state.settings.beside) return { conversation: true, code: pane === 'code', git: pane === 'git' };
  return { conversation: view === 'conversation', code: view === 'code', git: view === 'git' };
}

// Whether the frame of the session's workspace shows, with its code or with git.
export function workspaceShown() {
  const shown = viewsShown();
  return shown !== null && (shown.code || shown.git);
}

// The key of the conversation in view, or null when the open agent shows the view of its kind.
export function shownKey() {
  if (!state.agent) return state.selected;
  if (state.agent.shows === 'conversation') return state.agent.id;
  return null;
}

// The session whose composer takes images and quotes: the one in view on its own page, while it runs.
export function attachable() {
  if (state.page !== 'session' || state.agent) return null;
  const session = selectedSession();
  if (!session || !session.alive) return null;
  return session;
}
