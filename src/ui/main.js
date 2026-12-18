// Starts the page and reacts to what C# sends.
import { $, post, state, setState, setStatus } from './core.js';
import { ask, close, closeAll, hasLayer, topLayer, startTips, hideTip } from './layers.js';
import { startHeader, onHeaderChange, renderTabs, renderTools, openSearch, closeSearch, isSearching, searchText, selectedFolder } from './header.js';
import { startList, renderList, refreshSpot, matches, scrollTo } from './list.js';
import { startDrag, isDragging, cancelDrag } from './drag.js';
import { openAccountPage, receivePassword } from './account-page.js';
import { receiveLive, startLive } from './live-page.js';
import { openSettings, refreshSettings, showWelcome, hideWelcome } from './settings-page.js';

let first = true;

function renderBusy() {
  const { busy } = state;
  document.body.classList.toggle('isBusy', Boolean(busy));
  if (!busy) return;
  $('busyTitle').textContent = busy.title;
  $('busyDetail').textContent = busy.detail;
  $('busyCancel').style.visibility = busy.cancel ? 'visible' : 'hidden';
}

function render() {
  if (state.welcomed) hideWelcome();
  else { closeAll(); showWelcome(); }
  renderTabs();
  renderTools();
  renderList({ still: first });
  refreshSettings();
  renderBusy();
  refreshSpot();
}

// News from the Riot Client waits for a drag to end. The drop brings newer news of its own, so it gets to go first.
const DROP_MS = 250;
let held = null;
document.addEventListener('dragend-riftkey', () => setTimeout(() => { if (held) receive.state(held); }, DROP_MS));

const receive = {
  async state(message) {
    held = null;
    const startsBusy = message.busy && !state.busy;
    if (startsBusy) { closeAll(); closeSearch(); hideTip(); setStatus(''); }
    if (isDragging()) {
      if (!startsBusy) { held = message; return; }
      cancelDrag();
    }
    setState(message);
    if (first) await document.fonts.ready;
    render();
    if (!first) return;
    first = false;
    // Ready to be seen once this frame is on screen
    requestAnimationFrame(() => requestAnimationFrame(() => post('painted')));
  },
  status: ({ text }) => setStatus(text),
  window: ({ maximized }) => { if (maximized) document.body.dataset.max = ''; else delete document.body.dataset.max; },
  password: receivePassword,
  live: receiveLive,
  async ask(message) { post('answer', { id: message.id, ok: await ask(message) }); }
};

window.chrome.webview.addEventListener('message', event => receive[event.data.type]?.(event.data));

// ---- Keyboard ----

function onEscape() {
  const layer = topLayer();
  if (layer) (layer.onEscape ?? (() => close(layer)))();
  else if (isDragging()) cancelDrag();
  else closeSearch();
}

function onEnter(event) {
  // A focused button does its own thing, and so does a menu row
  if (event.target.closest('button')) return;
  // Closing a sheet moves focus to what opened it, and the same key press must not press that too
  event.preventDefault();
  const layer = topLayer();
  if (layer) { layer.onEnter?.(); return; }
  if (searchText() && matches().length) {
    const { id } = matches()[0];
    if (id !== state.active) post('signIn', { id });
  }
}

document.addEventListener('keydown', event => {
  if (event.key === 'Escape') { event.preventDefault(); onEscape(); return; }
  // A held Enter must not go on to confirm the sheet it just opened
  if (event.key === 'Enter' && event.repeat) { event.preventDefault(); return; }
  if (event.key === 'Enter') { onEnter(event); return; }
  if (event.key === 'Tab' && !hasLayer() && state.welcomed) { event.preventDefault(); return; }
  if (hasLayer() || state.busy || !state.welcomed) return;
  const isFind = event.ctrlKey && event.key.toLowerCase() === 'f';
  const isTyping = !event.ctrlKey && !event.altKey && !event.metaKey && /^[\p{L}\p{N}]$/u.test(event.key);
  if (isFind || (isTyping && !isSearching())) {
    event.preventDefault();
    openSearch(isFind ? '' : event.key);
  }
});

// Tab stays inside the sheet that is open. Next to a view the sidebar can be reached too.
document.addEventListener('focusin', event => {
  const layer = topLayer();
  if (layer && !layer.node.contains(event.target) && !(layer.isView && $('side').contains(event.target))) {
    layer.node.querySelector('input, button')?.focus();
  }
});

// The top edge resizes the window, as a title bar's would
$('sizebar').addEventListener('pointerdown', event => {
  if (event.button === 0) post('windowSize', { edge: event.target === $('sizebar') ? 'top' : 'left' });
});
// Only on an older WebView2, which cannot treat the strip as a title bar by itself
const TITLE_STRIP = 36;
const onStrip = event => !state.nativeDrag && event.button === 0 && event.clientY < TITLE_STRIP && !event.target.closest('button, input, .card, .folder, .sheet, .menu');
document.addEventListener('pointerdown', event => { if (onStrip(event)) post('windowMove'); });
document.addEventListener('dblclick', event => { if (onStrip(event)) post('windowMax'); });

document.addEventListener('contextmenu', event => event.preventDefault());
document.addEventListener('dragstart', event => event.preventDefault());

startHeader({ onAdd: () => openAccountPage(null, selectedFolder()), onSettings: openSettings });
onHeaderChange(jump => { if (jump) scrollTo(0); renderList(); });
$('busyCancel').addEventListener('click', () => post('cancel'));
startList();
startDrag();
startTips();
startLive();
post('ready');
