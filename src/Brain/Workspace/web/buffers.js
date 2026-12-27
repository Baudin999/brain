// The buffers: the files loaded into the workspace, and the buffers of other kinds, as a terminal, shown as a row of
// tabs across the top of the main pane, one per buffer in the order they were opened, each named as its kind names it,
// a file by its name. A file's buffer is read only and follows its file on disk, so it never has unsaved changes; a
// file that is gone from disk keeps its tab and the reader says so. Opening a file that has a buffer makes that buffer
// current. A click on a tab and the digits run buffer.show, ] and [ step to the next and the previous tab, and x closes
// the current tab; closing the current tab makes its neighbour current, and closing a tab does what its kind does on
// close.
'use strict';

// Shows the buffer of a path, as a click on its tab or a digit names it; the buffer follows its file on disk already, so
// nothing is read again.
async function buffersShow(ws, { path }) {
  const buffer = ws.buffers.find((one) => one.path === path);
  if (!buffer) throw new Refusal('that buffer has no tab');
  await showBuffer(ws, buffer);
}

// Shows the tab delta places from the current one, round the row.
async function buffersStep(ws, delta) {
  const count = ws.buffers.length;
  if (count === 0) throw new Refusal('no file is open');
  const at = ws.buffers.indexOf(ws.current);
  const next = (at + delta + count) % count;
  await showBuffer(ws, ws.buffers[next]);
}

// Closes the buffer a click names, or the current one. When it was current, the buffer after it is, or the one before
// it when it was the last. Keys the closed buffer had stay in the main pane, so a closed terminal does not hold them.
async function buffersClose(ws, { path }) {
  const wanted = path ?? ws.current?.path;
  const buffer = ws.buffers.find((one) => one.path === wanted);
  if (!buffer) throw new Refusal('no file is open');
  await kindOf(buffer).close?.(ws, buffer);
  const at = ws.buffers.indexOf(buffer);
  ws.buffers.splice(at, 1);
  if (buffer !== ws.current) return;
  const neighbour = ws.buffers[Math.min(at, ws.buffers.length - 1)] ?? null;
  const inMain = ws.focus === mainFocus(ws);
  ws.current = null;
  if (inMain) ws.focus = mainFocus(ws);
  await showBuffer(ws, neighbour);
}

function buffersName(buffer) {
  return kindOf(buffer).label(buffer);
}

function buffersTab(ws, buffer) {
  return html`
    <div class="tab-group" role="presentation">
      <button
        class="tab"
        type="button"
        role="tab"
        tabindex="-1"
        title=${buffer.path}
        aria-current=${String(buffer === ws.current)}
        @click=${() => execute('buffer.show', { path: buffer.path }, FROM.click)}
      >${buffersName(buffer)}</button>
      <button
        class="tab-close"
        type="button"
        tabindex="-1"
        aria-label=${`Close ${buffersName(buffer)}`}
        @click=${() => execute('buffer.close', { path: buffer.path }, FROM.click)}
      >×</button>
    </div>
  `;
}

function buffersView(ws) {
  if (ws.buffers.length === 0) return nothing;
  return html`<div class="tabs" role="tablist" aria-label="Open files">${ws.buffers.map((buffer) => buffersTab(ws, buffer))}</div>`;
}

// The keys apply in the tree and the reader, the two panes, and not under the bar or a page over the window.
const bufferKeys = (key, command, args) => ['tree', 'reader'].map((focus) => ({ key, focus, command, args }));

// A digit shows the tab at that place in the row, the first with 1.
const bufferDigits = ['1', '2', '3', '4', '5', '6', '7', '8', '9'].flatMap((digit) =>
  bufferKeys(digit, 'buffer.show', (ws) => ({ path: ws.buffers[Number(digit) - 1]?.path })),
);

plugin({
  name: 'buffers',
  commands: [
    { name: 'buffer.next', title: 'Buffers: next tab', budget: 100, run: (ws) => buffersStep(ws, 1) },
    { name: 'buffer.previous', title: 'Buffers: tab before', budget: 100, run: (ws) => buffersStep(ws, -1) },
    { name: 'buffer.show', title: 'Buffers: show a tab', budget: 100, run: buffersShow },
    { name: 'buffer.close', title: 'Buffers: close the tab', run: buffersClose },
  ],
  keys: [
    ...bufferKeys(']', 'buffer.next'),
    ...bufferKeys('[', 'buffer.previous'),
    ...bufferDigits,
    ...bufferKeys('x', 'buffer.close'),
  ],
  views: [{ slot: 'main', draw: buffersView }],
});
