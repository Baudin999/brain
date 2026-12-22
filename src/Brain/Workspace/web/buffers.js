// The buffers: the files loaded into the workspace, shown as a row of tabs across the top of the reader, one per buffer
// in the order they were opened, named by the file's name. A buffer is read only and follows its file on disk, so it
// never has unsaved changes; a file that is gone from disk keeps its tab and the reader says so. Opening a file that
// has a buffer makes that buffer current, so a click on a tab runs file.open. The keys step to the next and the
// previous tab and close the current one; closing the current tab makes its neighbour current.
'use strict';

// Moves the current buffer by delta tabs, round the row.
async function buffersStep(ws, delta) {
  const count = ws.buffers.length;
  if (count === 0) throw new Refusal('no file is open');
  const at = ws.buffers.indexOf(ws.current);
  ws.screen = null;
  await showBuffer(ws, ws.buffers[(at + delta + count) % count]);
}

// Closes the buffer a click names, or the current one. When it was current, the buffer after it is, or the one before
// it when it was the last.
async function buffersClose(ws, { path }) {
  const buffer = ws.buffers.find((one) => one.path === (path ?? ws.current?.path));
  if (!buffer) throw new Refusal('no file is open');
  const at = ws.buffers.indexOf(buffer);
  ws.buffers.splice(at, 1);
  if (buffer !== ws.current) return;
  ws.current = null;
  await showBuffer(ws, ws.buffers[Math.min(at, ws.buffers.length - 1)] ?? null);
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
        @click=${() => execute('file.open', { path: buffer.path }, FROM.click)}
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
const bufferKeys = (key, command) => ['tree', 'reader'].map((focus) => ({ key, focus, command }));

plugin({
  name: 'buffers',
  commands: [
    { name: 'buffer.next', title: 'Buffers: next tab', budget: 100, run: (ws) => buffersStep(ws, 1) },
    { name: 'buffer.previous', title: 'Buffers: tab before', budget: 100, run: (ws) => buffersStep(ws, -1) },
    { name: 'buffer.close', title: 'Buffers: close the tab', run: buffersClose },
  ],
  keys: [...bufferKeys(']', 'buffer.next'), ...bufferKeys('[', 'buffer.previous'), ...bufferKeys('x', 'buffer.close')],
  views: [{ slot: 'main', draw: buffersView }],
});
