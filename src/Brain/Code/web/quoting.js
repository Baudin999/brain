// Text selected in the conversation or in the information panel is quoted into the composer of the session in view,
// from the Quote button beside it or with Alt+Q. Under the image viewer, the file explorer, the history or the close
// confirm there is no Quote button, and Alt+Q quotes nothing.
import { state, draw, attachable } from '/state.js';
import { act } from '/records.js';
import { composerQuote } from '/components/composer.js';
import { quoteOfSelection } from '/components/quote.js';

// Reads the selection again: the Quote button follows it, as it moves with a scroll or a resize, and goes with it. Only
// a running session in view with no overlay over it takes a quote. It draws only when the button changed.
export function readQuote() {
  const open = attachable() && !state.viewer && !state.explorer && !state.closing && !state.history;
  let quote = null;
  if (open) {
    quote = quoteOfSelection(getSelection());
  }

  if (sameQuote(quote, state.quote)) return;
  if (!quote && !state.quote) return;
  state.quote = quote;
  draw();
}

// Whether two quotes are the same text in the same place; a missing quote is the same as none only in readQuote.
function sameQuote(one, other) {
  if (!one || !other) return false;
  return one.text === other.text && one.top === other.top && one.left === other.left;
}

// Puts the selected text in the composer of the session in view as a quote; the selection goes, so the cursor stays in
// the box. True when it did.
export async function quote() {
  readQuote();
  const session = attachable();
  if (!state.quote || !session) return false;
  const text = state.quote.text;
  return act('quote.add', session.id, null, async () => {
    getSelection().removeAllRanges();
    const quoted = composerQuote(session.id, text);
    state.quote = null;
    return quoted;
  });
}
