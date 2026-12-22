// The buffers: the files loaded into the workspace, shown as a row of tabs across the top of the reader, one per buffer
// in the order they were opened, named by the file's name. A buffer is read only and follows its file on disk, so it
// never has unsaved changes; a file that is gone from disk keeps its tab and the reader says so. Opening a file that
// has a buffer makes that buffer current. A click on a tab and the keys that step to the next and the previous tab all
// run buffer.show, and a key closes the current tab; closing the current tab makes its neighbour current.
'use strict';

// Shows the buffer of a path; the one way a buffer becomes current but by a file opened. The buffer follows its file on
// disk already, so nothing is read again.
async function buffersShow(ws, { path }) {
  const buffer = ws.buffers.find((one) => one.path === path);
  if (!buffer) throw new Refusal('no file is open');
  await showBuffer(ws, buffer);
}

// The path of the tab delta places from the current one, round the row; undefined with no tab.
function buffersBeside(ws, delta) {
  const count = ws.buffers.length;
  if (count === 0) return undefined;
  const at = ws.buffers.indexOf(ws.current);
  const next = (at + delta + count) % count;
  return ws.buffers[next].path;
}

// Closes the buffer a click names, or the current one. When it was current, the buffer after it is, or the one before
// it when it was the last.
async function buffersClose(ws, { path }) {
  const wanted = path ?? ws.current?.path;
  const buffer = ws.buffers.find((one) => one.path === wanted);
  if (!buffer) throw new Refusal('no file is open');
  const at = ws.buffers.indexOf(buffer);
  ws.buffers.splice(at, 1);
  if (buffer !== ws.current) return;
  const neighbour = ws.buffers[Math.min(at, ws.buffers.length - 1)] ?? null;
  ws.current = null;
  await showBuffer(ws, neighbour);
}

function buffersName(buffer) {
  return buffer.path.slice(buffer.path.lastIndexOf('/') + 1);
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

plugin({
  name: 'buffers',
  commands: [
    { name: 'buffer.show', title: 'Buffers: show the next or the previous tab', budget: 100, run: buffersShow },
    { name: 'buffer.close', title: 'Buffers: close the tab', run: buffersClose },
  ],
  keys: [
    ...bufferKeys(']', 'buffer.show', (ws) => ({ path: buffersBeside(ws, 1) })),
    ...bufferKeys('[', 'buffer.show', (ws) => ({ path: buffersBeside(ws, -1) })),
    ...bufferKeys('x', 'buffer.close'),
  ],
  views: [{ slot: 'main', draw: buffersView }],
});
