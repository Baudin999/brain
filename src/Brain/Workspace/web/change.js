// What is picked from the railroad, read only: a commit with its message, a lane as one change with its story, or what
// is uncommitted in another worktree; with its files, and the diff of the file the cursor is on. The workspace's own
// uncommitted work is no change here: staging, in git.js, shows it.
//
// A commit never changes, so it is read once while it stays picked. Another worktree's work is read again when git
// moved or a file in it changed, which the workspace's watch sees for a worktree inside the folder; for one outside it,
// r reads again what is picked, and F5 everything.
'use strict';

const CHANGE_DATE = { dateStyle: 'medium', timeStyle: 'short' };

// What a row of the railroad has the change read from: its key, and the calls for its files and for a file's patch. A
// lane that brought no commit of its own has no files.
function changeSource(ws, row) {
  const lane = ws.rail.lanes[row.lane];
  if (row.kind === 'end') {
    const tree = `worktree=${encodeURIComponent(lane.worktree)}`;
    return { key: `worktree ${lane.worktree}`, live: true, files: `/api/railroad/worktree?${tree}`, patch: () => `/api/railroad/worktree/patch?${tree}` };
  }
  if (row.kind === 'commit') return changeBetween(null, row.hash);
  if (lane.from === lane.to) return { key: `empty ${row.key}`, live: false, files: null };
  return changeBetween(lane.from ?? null, lane.to);
}

// The change from one commit to another, or to a commit from its parent; its patches are of what the server compared.
function changeBetween(from, to) {
  let since = '';
  if (from) since = `&from=${from}`;
  const patch = (read) => {
    if (!read.from) return `/api/railroad/change/patch?to=${read.to}`;
    return `/api/railroad/change/patch?to=${read.to}&from=${read.from}`;
  };
  return { key: `change ${from ?? ''} ${to}`, live: false, files: `/api/railroad/change?to=${to}${since}`, patch };
}

// Reads the change of what is picked, again when fresh says what it reads from may have moved. The keys can pass over
// many rows in a row, so it waits a frame and reads only what the cursor still is on. A worktree's row then counts the
// files listed here.
async function changeRead(ws, fresh) {
  await frame();
  if (!gitShown(ws) || railOnOwn(ws)) return;
  const row = railPicked(ws);
  const source = changeSource(ws, row);
  const same = ws.change.key === source.key;
  if (same && !(fresh && source.live)) return;
  const worktree = source.live ? ws.rail.lanes[row.lane].worktree : null;
  const counting = railCounting(ws);
  let read = { files: [] };
  let problem = null;
  try {
    if (source.files) read = await ask(source.files);
  } catch (error) {
    if (!(error instanceof Refusal)) throw error;
    problem = error.message;
  }
  if (worktree && !problem) railCounted(ws, counting, { worktree, files: read.files.length, cut: read.cut });
  if (railPicked(ws)?.key !== row.key) return;
  let cursor = read.files[0]?.path ?? null;
  if (same && read.files.some((file) => file.path === ws.change.cursor)) cursor = ws.change.cursor;
  Object.assign(ws.change, { key: source.key, source, read, problem, cursor });
  if (!same) ws.change.patch = null;
  await changePatch(ws);
}

// Reads the patch of the file the cursor is on; one that comes after the cursor or what is picked moved on is dropped.
async function changePatch(ws) {
  const { key, source, read, cursor } = ws.change;
  if (cursor === null) {
    ws.change.patch = null;
    return;
  }
  const patch = await ask(`${source.patch(read)}&path=${encodeURIComponent(cursor)}`);
  if (ws.change.key !== key || ws.change.cursor !== cursor) return;
  ws.change.patch = patch;
}

async function changeMove(ws, delta) {
  const files = ws.change.read.files;
  if (files.length === 0) return;
  const at = files.findIndex((file) => file.path === ws.change.cursor);
  await changeFile(ws, { path: files[Math.max(0, Math.min(files.length - 1, at + delta))].path });
}

async function changeFile(ws, { path }) {
  if (path === ws.change.cursor && ws.focus === 'files') return;
  ws.focus = 'files';
  ws.change.cursor = path;
  await changePatch(ws);
}

// Whether paths that changed on disk lie in the worktree that is picked.
function changeTouched(ws, paths) {
  const row = railPicked(ws);
  if (row?.kind !== 'end') return false;
  const tree = `${ws.rail.lanes[row.lane].worktree}/`;
  return paths.some((path) => `${ws.root}/${path}`.startsWith(tree));
}

// ---- Drawing ----

function changeWhen(at) {
  if (!at) return 'at a time nothing saw';
  return new Date(at).toLocaleString([], CHANGE_DATE);
}

const CHANGE_EVENTS = {
  created: () => 'Created',
  rebased: (event) => `Rebased onto ${event.what.slice(0, 7)}`,
  landed: () => 'Landed',
  merged: () => 'Merged',
  'branch deleted': () => 'Branch deleted',
  'worktree deleted': (event) => `Worktree ${railFolder(event.what)} deleted`,
};

function changeEvent(event) {
  return html`<li>${CHANGE_EVENTS[event.kind](event)}, ${changeWhen(event.at)}</li>`;
}

// The head of a lane's row: its name, the folder of its worktree, and its story.
function changeLane(lane) {
  return html`
    <h2 class="pane-title">${railName(lane)}</h2>
    ${lane.worktree ? html`<p class="ws-git-branch">${lane.worktree}</p>` : nothing}
    <ul class="ws-change-story">${lane.events.map(changeEvent)}</ul>
  `;
}

// The head of a commit's row: its subject, who made it and when, and the rest of its message.
function changeCommit(row, read) {
  const message = read.message ?? row.subject;
  const at = message.indexOf('\n');
  let subject = message;
  let rest = '';
  if (at >= 0) {
    subject = message.slice(0, at);
    rest = message.slice(at).trim();
  }
  let made = row.hash.slice(0, 10);
  if (read.author) made = `${made} · ${read.author} · ${changeWhen(read.at)}`;
  return html`
    <h2 class="pane-title">${subject}</h2>
    <p class="ws-git-branch">${made}</p>
    ${rest ? html`<p class="ws-change-message">${rest}</p>` : nothing}
  `;
}

function changeHead(ws, row, read) {
  if (row.kind === 'commit') return changeCommit(row, read);
  return changeLane(ws.rail.lanes[row.lane]);
}

function changeNone(ws, row) {
  if (ws.change.problem) return ws.change.problem;
  if (row.kind === 'end') return 'Nothing is uncommitted.';
  return 'No file changed.';
}

function changeView(ws) {
  const row = railPicked(ws);
  const current = ws.change.key === changeSource(ws, row).key;
  const read = current ? ws.change.read : { files: [] };
  const patch = current ? ws.change.patch : null;
  const files = read.files;
  let none = nothing;
  if (current && files.length === 0) none = html`<p class="ws-git-none">${changeNone(ws, row)}</p>`;
  let cut = nothing;
  if (read.cut) cut = html`<p class="ws-git-none" role="status">The list stops at its first ${files.length} files.</p>`;
  const pick = (file) => execute('change.file', { path: file.path }, FROM.click);
  return html`
    <div class="ws-change">
      <div class="ws-change-head">
        <header class="pane-head">${changeHead(ws, row, read)}</header>
      </div>
      <section class="ws-git-list" data-side="files" aria-label="Files" ?data-focus=${!ws.away && ws.focus === 'files'}>
        <header class="pane-head compact"><h2 class="pane-title">${row.kind === 'end' ? 'Uncommitted' : 'Files'}</h2><span class="ws-git-meta">${files.length}</span></header>
        <ol class="ws-git-files" role="listbox" aria-label="Files">${files.map((file) => gitFileRow(file, current && file.path === ws.change.cursor, pick))}</ol>
        ${none}${cut}
      </section>
      ${gitDiffArea(patch?.path ?? 'Diff', '', gitPatchBody(patch))}
    </div>
  `;
}

plugin({
  name: 'change',
  // key names what was read, source how, read is the server's answer, and cursor the file whose patch shows.
  state: { key: null, source: null, read: { files: [] }, problem: null, cursor: null, patch: null },
  commands: [
    { name: 'change.read', title: 'Change: read what is picked again', budget: 200, run: (ws, { fresh }) => changeRead(ws, fresh === true) },
    { name: 'change.down', title: 'Change: next file', budget: 100, run: (ws) => changeMove(ws, 1) },
    { name: 'change.up', title: 'Change: file before', budget: 100, run: (ws) => changeMove(ws, -1) },
    { name: 'change.file', title: 'Change: read a file’s diff', budget: 100, run: (ws, { path }) => changeFile(ws, { path: path ?? ws.change.cursor }) },
  ],
  keys: [
    { key: 'r', focus: 'rail', command: 'change.read', args: () => ({ fresh: true }) },
    { key: 'j', focus: 'files', command: 'change.down' },
    { key: 'ArrowDown', focus: 'files', command: 'change.down' },
    { key: 'k', focus: 'files', command: 'change.up' },
    { key: 'ArrowUp', focus: 'files', command: 'change.up' },
    { key: 'Enter', focus: 'files', command: 'change.file' },
  ],
});
