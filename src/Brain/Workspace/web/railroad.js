// The railroad: how the repo's work came together, in the git view, and what everything else in the view is picked
// from. The server lays it out; here it is drawn: a row for each commit and for the head of each lane, the newest
// first, and beside the rows their tracks. The first track is the default branch. A landing is a ring on it with the
// lane it brought under it, and a merged branch a lane under its merge commit with a ring at its head; a branch or
// worktree that has not landed is a lane that starts at its open end and runs down to where it left; one that was
// deleted without landing ends in a cross on a dashed track. A row that was deleted says when, or only that it was when
// nothing saw it go: a time is never guessed. A worktree's row says how much is uncommitted in it, which is read apart,
// so the railroad never waits for it.
//
// The keys move a cursor over the rows, and what is under it shows beside: the open end of the checkout the workspace
// is in shows staging, and every other row its change, which change.js reads. The railroad reads again when git moves,
// and older history as the end of what was read comes near.
'use strict';

// How many commits of the default branch are read at first, and how many more each time the end comes near.
const RAIL_COUNT = 200;
// The height of a row and the width of a track, in pixels; the rows take their height from the drawing beside them.
const RAIL_ROW = 26;
const RAIL_STEP = 14;
// How many tones the lanes take in turn; the default branch has a tone of its own, 0.
const RAIL_TONES = 5;
// How near the end of the rows the user scrolls, in rows, before older history is read.
const RAIL_NEAR = 20;

const RAIL_DELETED = ['branch deleted', 'worktree deleted'];

// What a row is, which stays the same as the railroad grows around it. Two lanes may be deleted at one commit, so a
// deleted one is told by its times and its worktree too.
function railId(rail, row) {
  if (row.kind === 'commit') return row.hash;
  const lane = rail.lanes[row.lane];
  if (row.kind === 'end') return `end ${lane.worktree}`;
  if (row.kind === 'branch') return `branch ${lane.name}`;
  if (row.kind !== 'deleted') return `${row.kind} ${lane.name} ${lane.to}`;
  const [made] = lane.events;
  return `deleted ${railName(lane)} ${lane.to} ${made.at} ${row.at}`;
}

// The rows, each with a key of its own: what it is, numbered when nothing tells two of them apart.
function railKeyed(rail) {
  const seen = new Map();
  const rows = [];
  for (const row of rail.rows) {
    const id = railId(rail, row);
    const count = (seen.get(id) ?? 0) + 1;
    seen.set(id, count);
    let key = id;
    if (count > 1) key = `${id} ${count}`;
    rows.push({ ...row, key });
  }
  return rows;
}

// The row under the cursor; null when the railroad has none, as in a repo without a commit.
function railPicked(ws) {
  return ws.rail.rows.find((row) => row.key === ws.rail.at) ?? null;
}

// The open end of the checkout the workspace is in, or null when the railroad has none.
function railOwn(rail) {
  return rail.rows.find((row) => row.kind === 'end' && rail.lanes[row.lane].own) ?? null;
}

// What is picked is the workspace's own uncommitted work, which the user stages and commits.
function railOnOwn(ws) {
  const row = railPicked(ws);
  if (!row) return true;
  return row.key === railOwn(ws.rail)?.key;
}

// Reads the railroad. The cursor stays on its row, or goes to the open end of the workspace's own checkout when its row
// is gone. An answer that a later one overtook is dropped.
async function railRead(ws) {
  ws.rail.reads += 1;
  const read = ws.rail.reads;
  const rail = await ask(`/api/railroad?count=${ws.rail.count}`);
  if (read !== ws.rail.reads) return;
  const rows = railKeyed(rail);
  Object.assign(ws.rail, { default: rail.default ?? null, lanes: rail.lanes, rows, columns: rail.columns, more: rail.more });
  if (!railPicked(ws)) ws.rail.at = railOwn(ws.rail)?.key ?? null;
}

async function railOlder(ws) {
  ws.rail.count += RAIL_COUNT;
  await railRead(ws);
}

// Reads older history, which may say more of a lane already picked, so that is read again when it does.
async function railMore(ws, args, source) {
  if (!ws.rail.more) throw new Refusal('all of the history is read');
  await railOlder(ws);
  execute('change.read', {}, source);
}

// Counts what is uncommitted in the worktrees named, or in every one. Counts read later win over those read before them.
async function railCount(ws, { worktrees = [] }) {
  const read = railCounting(ws);
  const named = worktrees.map((path) => `worktree=${encodeURIComponent(path)}`).join('&');
  const counts = await ask(`/api/railroad/uncommitted?${named}`);
  for (const count of counts) railCounted(ws, read, count);
}

// The number of a read of what is uncommitted, taken as it begins.
function railCounting(ws) {
  ws.rail.countings += 1;
  return ws.rail.countings;
}

function railCounted(ws, read, { worktree, files, cut }) {
  if (ws.rail.counts.get(worktree)?.read > read) return;
  ws.rail.counts.set(worktree, { read, files, cut });
}

// The other worktrees that paths changed on disk lie in.
function railTouched(ws, paths) {
  const others = ws.rail.lanes.filter((lane) => lane.worktree && !lane.own).map((lane) => lane.worktree);
  return others.filter((tree) => paths.some((path) => `${ws.root}/${path}`.startsWith(`${tree}/`)));
}

// Puts the cursor on the row at a place in the rows and has what it is on read, which draws once it came.
function railTo(ws, place, source) {
  const row = ws.rail.rows[place];
  if (!row) return;
  ws.rail.at = row.key;
  ws.focus = 'rail';
  execute('change.read', {}, source);
}

async function railMove(ws, delta, source) {
  const at = ws.rail.rows.findIndex((row) => row.key === ws.rail.at);
  if (at + delta >= ws.rail.rows.length && ws.rail.more) await railOlder(ws);
  railTo(ws, Math.max(0, Math.min(ws.rail.rows.length - 1, at + delta)), source);
}

function railPick(ws, { key }, source) {
  if (key === undefined) throw new Refusal('no row was picked');
  railTo(ws, ws.rail.rows.findIndex((row) => row.key === key), source);
}

// Puts the cursor on the workspace's own open end, where staging and the message are.
function railToOwn(ws) {
  ws.rail.at = railOwn(ws.rail)?.key ?? null;
}

// Gives the keys to what is picked: the lists of staging, or the files of a change.
function railEnter(ws) {
  if (railOnOwn(ws)) {
    ws.focus = 'git';
    return;
  }
  ws.focus = 'files';
}

function railBack(ws) {
  ws.focus = 'rail';
}

// ---- The tracks ----

const railX = (column) => column * RAIL_STEP + RAIL_STEP;
const railY = (row) => row * RAIL_ROW + RAIL_ROW / 2;

// The tone of a lane's track and marks: the default branch's own, or one of the others in turn.
function railTone(index) {
  if (index === 0) return 0;
  return ((index - 1) % RAIL_TONES) + 1;
}

// A curve from one track's row to another's, the row under it.
function railCurve(x, y) {
  return `c 0 ${RAIL_ROW * 0.6} ${x} ${RAIL_ROW * 0.4} ${x} ${y}`;
}

// The path of a lane: from the row it joined, or its own head, down its column, and into the row it left. One that
// left a row not read yet runs off the end.
function railPath(rail, lane) {
  const x = railX(lane.column);
  let start = lane.top;
  let path = `M ${x} ${railY(lane.top)}`;
  if (lane.joinRow !== null) {
    const from = railX(lane.joinColumn);
    start = lane.joinRow + 1;
    path = `M ${from} ${railY(lane.joinRow)} ${railCurve(x - from, RAIL_ROW)}`;
  }
  if (lane.forkRow === null) return `${path} V ${rail.rows.length * RAIL_ROW}`;
  const last = Math.max(start, lane.forkRow - 1);
  return `${path} V ${railY(last)} ${railCurve(railX(lane.forkColumn) - x, RAIL_ROW)}`;
}

// The default branch's track: from its head to its last commit, and off the end while older history waits.
function railMainPath(rail) {
  const x = railX(0);
  let end = railY(rail.rows.length - 1);
  if (rail.more) end = rail.rows.length * RAIL_ROW;
  return `M ${x} ${railY(0)} V ${end}`;
}

function railTrack(rail, lane, index) {
  const path = index === 0 ? railMainPath(rail) : railPath(rail, lane);
  return svg`<path class="rail-track" data-tone=${railTone(index)} data-kind=${lane.kind} d=${path}></path>`;
}

function railNode(row, at) {
  const x = railX(row.column);
  const y = railY(at);
  if (row.kind === 'deleted') {
    return svg`<path class="rail-node" data-kind="deleted" d=${`M ${x - 4} ${y - 4} l 8 8 m 0 -8 l -8 8`}></path>`;
  }
  const size = row.kind === 'commit' ? 3.5 : 5;
  return svg`<circle class="rail-node" data-tone=${railTone(row.lane)} data-kind=${row.kind} cx=${x} cy=${y} r=${size}></circle>`;
}

function railTracks(rail) {
  const width = railX(rail.columns);
  const height = rail.rows.length * RAIL_ROW;
  // The lanes first and the default branch over them, then the nodes over every track.
  const tracks = rail.lanes.map((lane, index) => railTrack(rail, lane, index)).reverse();
  return html`<svg class="ws-rail-tracks" width=${width} height=${height} aria-hidden="true">${tracks}${rail.rows.map(railNode)}</svg>`;
}

// ---- The rows ----

const RAIL_CLOCK = { hour: '2-digit', minute: '2-digit' };
const RAIL_DAY = { month: 'short', day: 'numeric' };

// A time as short as it can be read: today's as the clock, this year's as its day, an older one's as its day and year.
// What is picked says its time in full.
function railTime(at) {
  if (!at) return '';
  const time = new Date(at);
  const now = new Date();
  if (time.toDateString() === now.toDateString()) return time.toLocaleTimeString([], RAIL_CLOCK);
  if (time.getFullYear() === now.getFullYear()) return time.toLocaleDateString([], RAIL_DAY);
  return time.toLocaleDateString([], { ...RAIL_DAY, year: 'numeric' });
}

function railFolder(path) {
  return path.slice(path.lastIndexOf('/') + 1);
}

function railName(lane) {
  if (lane.name) return lane.name;
  const gone = lane.events.find((event) => event.kind === 'worktree deleted');
  return railFolder(lane.worktree ?? gone?.what ?? 'no branch');
}

const railGone = (lane) => lane.events.filter((event) => RAIL_DELETED.includes(event.kind));

// What a deletion says, with its time when it has one.
const railGoneNote = (event) => `${event.kind} ${railTime(event.at)}`.trim();

// What the deletions of a lane that ended in one say: the last one's time is its row's own.
function railEndNotes(lane) {
  const gone = railGone(lane);
  return [...gone.slice(0, -1).map(railGoneNote), gone.at(-1).kind];
}

// How much of a checkout is uncommitted.
function railUncommitted(count, cut) {
  if (cut) return `more than ${count} files uncommitted`;
  if (count === 0) return 'nothing uncommitted';
  if (count === 1) return '1 file uncommitted';
  return `${count} files uncommitted`;
}

// The small print of a lane's head: what it is, its worktree when its name does not say it, and what was deleted. How
// much is uncommitted comes first, since the row's edge cuts what is last.
function railNotes(ws, row, lane) {
  if (row.kind === 'deleted') return railEndNotes(lane);
  if (row.kind === 'landing') return ['landed', ...railGone(lane).map(railGoneNote)];
  if (row.kind === 'branch') return ['branch', ...railGone(lane).map(railGoneNote)];
  if (row.kind === 'merged') return ['merged', ...railGone(lane).map(railGoneNote)];
  if (lane.own) return [railUncommitted(ws.git.files.length, ws.git.cut)];
  const rebased = lane.events.findLast((event) => event.kind === 'rebased');
  const notes = ['worktree'];
  if (lane.name && railFolder(lane.worktree) !== lane.name) notes[0] = `worktree ${railFolder(lane.worktree)}`;
  if (rebased) notes.push(`rebased onto ${rebased.what.slice(0, 7)}`);
  const count = ws.rail.counts.get(lane.worktree);
  if (count) notes.unshift(railUncommitted(count.files, count.cut));
  return notes;
}

function railWords(ws, row) {
  if (row.kind === 'commit') return html`<span class="rail-subject">${row.subject}</span>`;
  const lane = ws.rail.lanes[row.lane];
  return html`
    <span class="rail-name" data-tone=${railTone(row.lane)}>${railName(lane)}</span>
    <span class="rail-note">${railNotes(ws, row, lane).join(' · ')}</span>
  `;
}

function railRowView(ws, row) {
  return html`
    <li role="none">
      <button
        class="row option rail"
        type="button"
        role="option"
        tabindex="-1"
        data-kind=${row.kind}
        data-key=${row.key}
        aria-selected=${String(row.key === ws.rail.at)}
        @click=${() => execute('rail.pick', { key: row.key }, FROM.click)}
      >${railWords(ws, row)}<span class="rail-time">${railTime(row.at)}</span></button>
    </li>
  `;
}

// Older history is read before the user scrolls to the end of what was.
function onRailScroll(event) {
  const pane = event.currentTarget;
  const left = pane.scrollHeight - pane.scrollTop - pane.clientHeight;
  if (!workspace.rail.more || workspace.rail.growing || left > RAIL_NEAR * RAIL_ROW) return;
  workspace.rail.growing = true;
  execute('rail.more', {}, FROM.click).finally(() => {
    workspace.rail.growing = false;
  });
}

function railBody(ws) {
  if (ws.rail.reads === 0) return nothing;
  if (ws.rail.rows.length === 0) return html`<p class="ws-git-none">There is no default branch with a commit to draw.</p>`;
  return html`
    <div class="ws-rail-body">
      ${railTracks(ws.rail)}
      <ol class="ws-rail-rows" role="listbox" aria-label="Railroad">${ws.rail.rows.map((row) => railRowView(ws, row))}</ol>
    </div>
  `;
}

function railView(ws) {
  return html`
    <section class="ws-rail" aria-label="Railroad" ?data-focus=${!ws.away && ws.focus === 'rail'}>
      <header class="pane-head compact"><h2 class="pane-title">Railroad</h2><span class="ws-git-meta">${ws.rail.default ?? ''}</span></header>
      <div class="ws-rail-scroll" id="rail" @scroll=${onRailScroll}>${railBody(ws)}</div>
    </section>
  `;
}

// The row the cursor was last brought into view on: only a move of the cursor scrolls, never a railroad that grew.
let railSeen = null;

function railPainted(host) {
  if (!host.querySelector('#rail')) {
    railSeen = null;
    return;
  }
  if (workspace.rail.at === railSeen) return;
  railSeen = workspace.rail.at;
  host.querySelector('.row.rail[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
}

plugin({
  name: 'rail',
  // reads and countings count the reads asked for, so the last one wins; at is the key of the row under the cursor, and
  // counts what is uncommitted in each other worktree, by its path: { read, files, cut }.
  state: { default: null, lanes: [], rows: [], columns: 0, more: false, count: RAIL_COUNT, reads: 0, growing: false, at: null, countings: 0, counts: new Map() },
  commands: [
    { name: 'rail.down', title: 'Railroad: next row', run: (ws, args, source) => railMove(ws, 1, source) },
    { name: 'rail.up', title: 'Railroad: row before', run: (ws, args, source) => railMove(ws, -1, source) },
    { name: 'rail.pick', title: 'Railroad: pick the first row, the last one read, or the one clicked', run: railPick },
    { name: 'rail.more', title: 'Railroad: read older history', budget: 200, run: railMore },
    { name: 'rail.count', title: 'Railroad: count what is uncommitted in the worktrees', budget: 200, run: railCount },
    { name: 'rail.enter', title: 'Railroad: move to the files of what is picked', run: railEnter },
    { name: 'rail.back', title: 'Railroad: back to its rows', run: railBack },
  ],
  keys: [
    { key: 'j', focus: 'rail', command: 'rail.down' },
    { key: 'ArrowDown', focus: 'rail', command: 'rail.down' },
    { key: 'k', focus: 'rail', command: 'rail.up' },
    { key: 'ArrowUp', focus: 'rail', command: 'rail.up' },
    { key: 'g', focus: 'rail', command: 'rail.pick', args: (ws) => ({ key: ws.rail.rows[0]?.key }) },
    { key: 'G', focus: 'rail', command: 'rail.pick', args: (ws) => ({ key: ws.rail.rows.at(-1)?.key }) },
    { key: 'm', focus: 'rail', command: 'rail.more' },
    { key: 'w', focus: 'rail', command: 'rail.count' },
    { key: 'l', focus: 'rail', command: 'rail.enter' },
    { key: 'ArrowRight', focus: 'rail', command: 'rail.enter' },
    { key: 'Enter', focus: 'rail', command: 'rail.enter' },
    { key: 'Tab', focus: 'rail', command: 'rail.enter' },
    { key: 'h', focus: 'files', command: 'rail.back' },
    { key: 'ArrowLeft', focus: 'files', command: 'rail.back' },
    { key: 'Escape', focus: 'files', command: 'rail.back' },
    { key: 'Tab', focus: 'files', command: 'rail.back' },
    { key: 'Escape', focus: 'git', command: 'rail.back' },
  ],
});
