// The markdown component: the one way both windows draw markdown. It returns an element, the prose of text, with every
// mermaid fence in it drawn by the component itself, so no page draws diagrams after a render. A click on a drawn
// diagram sends an open-image event, bubbling, with the diagram in its detail, for the window to open in its image
// viewer. A page whose layout depends on a diagram's height listens for the diagrams-drawn event the element sends,
// bubbling, once its diagrams are in place.
//
// Options: links turns a link's target into the path of a file the page opens, or null for a target that is no file;
// mark says how a block of source lines is marked, as markdown.js takes them; className adds a class to the prose.
import { drawDiagrams, markdownParts, markdownWithDiagrams } from '/diagrams.js';

export function markdownView(text, { links = null, mark = null, className = '' } = {}) {
  const prose = document.createElement('div');
  prose.className = `prose ${className}`.trim();
  prose.innerHTML = markdownWithDiagrams(text, links, mark);
  prose.addEventListener('click', onProseClick);
  drawDiagrams(prose);
  return prose;
}

// Markdown that grows: the element is made once, and update(text) changes only the parts of it whose html changed, so
// a part that did not change, a diagram above all, is neither parsed into the page nor drawn again. A mermaid fence is
// drawn once it is closed. afterPart(element) runs on each part that was written, as withWrapToggles does.
export function liveMarkdownView(afterPart = null) {
  const prose = document.createElement('div');
  prose.className = 'prose';
  prose.addEventListener('click', onProseClick);
  const kept = [];
  const update = (text) => {
    const parts = markdownParts(text);
    for (let index = 0; index < parts.length; index++) {
      if (kept[index]?.html === parts[index]) {
        continue;
      }
      if (!kept[index]) {
        const element = document.createElement('div');
        element.style.display = 'contents';
        prose.append(element);
        kept[index] = { element, html: null };
      }
      kept[index].html = parts[index];
      kept[index].element.innerHTML = parts[index];
      afterPart?.(kept[index].element);
      drawDiagrams(kept[index].element);
    }
    for (const gone of kept.splice(parts.length)) {
      gone.element.remove();
    }
  };
  return { element: prose, update };
}

function onProseClick(event) {
  const drawn = event.target.closest('figure.diagram svg');
  if (!drawn) {
    return;
  }
  drawn.dispatchEvent(new CustomEvent('open-image', { bubbles: true, detail: { node: drawn } }));
}
