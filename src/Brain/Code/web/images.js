// Images reach the composer of the session in view by one attach path: dropped on the window, pasted, or attached from
// the file explorer, which Alt+P opens over the window, in the folder last attached from. The explorer reads the disk
// through the server only, and the server remembers a folder once an image was attached from it. A thumbnail in the
// conversation, and an image the explorer previews, open in the image viewer, over the explorer when it is open. The
// explorer and the viewer each take their own keys while they are open.
import { nothing } from '/lit-html.js';
import { imageViewer, imageViewerKey, imageViewerDo, imageViewerView } from '/components/image-viewer.js';
import {
  fileExplorer, fileExplorerColumns, fileExplorerKey, fileExplorerMarked, fileExplorerReveal, fileExplorerShow, fileExplorerThumb,
  fileExplorerUnseen, fileExplorerView,
} from '/components/file-explorer.js';
import { composerAttach } from '/components/composer.js';
import { attachProblem, dataUrlOf, imageOfFile, isImageFile, thumbnailOf } from '/attach.js';
import { state, draw, attachable } from '/state.js';
import { act, timed, READ_BUDGET_MS } from '/records.js';
import { ask } from '/server.js';
import { readQuote } from '/quoting.js';

// How many thumbnails the explorer reads at once.
const THUMB_READS = 4;
let thumbReads = 0;

function sayExplorerProblem(message) {
  state.explorerProblem = message;
}

// A user's action in the file explorer: its failure shows in the explorer, the one place he looks while it is open.
function explore(name, args, budget, work) {
  state.explorerProblem = null;
  return timed(name, args, budget, work, sayExplorerProblem);
}

// The one attach path: a drop, a paste and the explorer each end here. The images go to the composer of the session in
// view; what stops them is said instead, and null once they wait there.
function attach(images) {
  const session = attachable();
  if (!session) return 'Open a running session to attach images to it.';
  const problems = images.map(attachProblem).filter((problem) => problem !== null);
  if (problems.length > 0) return problems.join('\n');
  composerAttach(session.id, images);
  return null;
}

// Attaches the images among dropped or pasted files.
async function attachFiles(files, how) {
  const images = files.filter(isImageFile);
  if (images.length === 0) return;
  await act(`images.${how}`, String(images.length), null, async () => {
    const read = await Promise.all(images.map(imageOfFile));
    const refused = attach(read);
    if (refused) throw new Error(refused);
  });
}

export function pasted(event) {
  const files = [...(event.clipboardData?.files || [])];
  if (!files.some(isImageFile)) return;
  event.preventDefault();
  attachFiles(files, 'paste');
}

function carriesFiles(event) {
  return [...(event.dataTransfer?.types || [])].includes('Files');
}

// A file dragged over the window is taken by it, so a drop never leaves the window for the file.
export function draggedOver(event) {
  if (!carriesFiles(event)) return;
  event.preventDefault();
}

export function dropped(event) {
  if (!carriesFiles(event)) return;
  event.preventDefault();
  attachFiles([...event.dataTransfer.files], 'drop');
}

// The explorer's places: Pictures, the session's own folder, and the folders last attached from.
function placesOf(places, session) {
  const shown = [{ name: 'Pictures', path: places.pictures }, { name: 'This session', path: session.cwd }];
  for (const path of places.recent) {
    if (shown.some((place) => place.path === path)) continue;
    const name = path.slice(path.lastIndexOf('/') + 1);
    shown.push({ name, path });
  }
  return shown;
}

export async function openExplorer() {
  const session = attachable();
  if (!session) return;
  const places = await act('explorer.open', session.id, READ_BUDGET_MS, async () => {
    const read = await ask('/api/places');
    state.explorer = fileExplorer(placesOf(read, session));
    state.explorerProblem = null;
    readQuote();
    return read;
  });
  if (!places) return;
  await enterFolder(places.start);
}

// Opens a folder, its first tile in view: where the explorer opens, or one the user picked.
async function enterFolder(path) {
  await explore('explorer.folder', path, READ_BUDGET_MS, async () => {
    const folder = await ask(`/api/folder?path=${encodeURIComponent(path)}`);
    if (!state.explorer) return;
    fileExplorerShow(state.explorer, folder);
  });
  fileExplorerReveal(document.getElementById('app'));
}

function closeExplorer() {
  act('explorer.close', '', null, async () => {
    state.explorer = null;
  });
}

async function readImage(path) {
  return ask(`/api/image?path=${encodeURIComponent(path)}`);
}

async function preview(path) {
  await explore('explorer.preview', path, null, async () => {
    const image = await readImage(path);
    const node = document.createElement('img');
    node.src = dataUrlOf(image);
    node.alt = image.name;
    state.viewer = imageViewer(node);
  });
}

function folderOf(path) {
  const end = path.lastIndexOf('/');
  if (end === 0) return '/';
  return path.slice(0, end);
}

// Attaches the marked images and closes the explorer; then the server remembers each folder they came from, and a
// failure of that shows in the window, since the explorer is gone.
async function attachMarked() {
  const paths = fileExplorerMarked(state.explorer);
  if (paths.length === 0) return;
  const attached = await explore('explorer.attach', String(paths.length), null, async () => {
    const images = await Promise.all(paths.map(readImage));
    const problem = attach(images);
    if (problem) throw new Error(problem);
    state.explorer = null;
    return true;
  });
  if (!attached) return;
  const folders = new Set(paths.map(folderOf));
  await act('explorer.remember', String(folders.size), null, async () => {
    for (const folder of folders) {
      await ask('/api/attached-from', { folder });
    }
  });
}

// Reads the thumbnails of the images the explorer shows in view, a few at once, each drawn small once read.
export function readThumbs() {
  const explorer = state.explorer;
  if (!explorer) return;
  const host = document.getElementById('app');
  for (const path of fileExplorerUnseen(explorer, host).slice(0, THUMB_READS - thumbReads)) {
    thumbReads++;
    readImage(path)
      .then((image) => thumbnailOf(dataUrlOf(image)))
      .then((thumb) => fileExplorerThumb(explorer, path, thumb))
      // An image that cannot be read or drawn keeps its blank tile, and is not read again.
      .catch(() => null)
      .finally(() => {
        thumbReads--;
        draw();
      });
  }
}

// An image of the conversation asked to open: the viewer shows it.
export function openImage(event) {
  state.viewer = imageViewer(event.detail.node);
  draw();
}

export function explorerView() {
  if (!state.explorer) return nothing;
  return fileExplorerView(state.explorer, {
    onOpen: enterFolder,
    onPreview: preview,
    onAttach: attachMarked,
    onClose: closeExplorer,
    onChange: draw,
    onScroll: readThumbs,
    problem: state.explorerProblem,
  });
}

function zoom(factor, x, y) {
  imageViewerDo(state.viewer, 'zoom', { factor, x, y });
  draw();
}

function pan(dx, dy) {
  imageViewerDo(state.viewer, 'pan', { dx, dy });
  draw();
}

export function viewerView() {
  if (!state.viewer) return nothing;
  return imageViewerView(state.viewer, { onZoom: zoom, onPan: pan });
}

export function viewerKeyed(event) {
  const done = imageViewerKey(state.viewer, event);
  if (done === null) return;
  event.preventDefault();
  event.stopPropagation();
  if (done === 'close') state.viewer = null;
  draw();
}

export function explorerKeyed(event) {
  const host = document.getElementById('app');
  const done = fileExplorerKey(state.explorer, event, fileExplorerColumns(host));
  if (!done) return;
  if (done.do === 'close') closeExplorer();
  if (done.do === 'open') enterFolder(done.path);
  if (done.do === 'preview') preview(done.path);
  if (done.do === 'attach') attachMarked();
  if (done.do === 'changed') draw();
  if (done.do === 'moved') {
    draw();
    fileExplorerReveal(host);
  }
}
