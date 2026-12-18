// The stack of things shown over the list: views, sheets, menus, plus tooltips.
import { $, el, button, icon, post } from './core.js';

const FADE_OUT_MS = 140;
const stack = [];

export const topLayer = () => stack[stack.length - 1];
export const hasLayer = () => stack.length > 0;

// The window's own three buttons sit outside the page, so they are told when a sheet darkens what is behind them
let dimmed = false;
function tellBackdrop() {
  const dim = stack.some(layer => layer.node.classList.contains('dim'));
  if (dim !== dimmed) post('backdrop', { dim });
  dimmed = dim;
}

function open(layer) {
  hideTip();
  layer.returnFocus = document.activeElement;
  stack.push(layer);
  tellBackdrop();
  $('layers').append(layer.node);
  // Two frames: one to draw it invisible, one to start the fade
  requestAnimationFrame(() => requestAnimationFrame(() => layer.node.classList.add('on')));
  return layer;
}

export function close(layer = topLayer()) {
  const at = stack.indexOf(layer);
  if (at < 0) return;
  stack.splice(at, 1);
  tellBackdrop();
  layer.node.classList.remove('on');
  layer.onClose?.();
  // The list itself is not walked with the keyboard, so nothing on it should keep a focus ring
  if (!stack.length) document.activeElement?.blur();
  else if (layer.returnFocus?.isConnected) layer.returnFocus.focus({ preventScroll: true });
  setTimeout(() => layer.node.remove(), FADE_OUT_MS);
}

export function closeAll() {
  while (stack.length) close();
}

// ---- Views ----

/** Settings and Live take the place of the list. The sidebar stays in reach. */
export function openView(name, title, body, { onClose } = {}) {
  closeAll();
  const node = el('section', 'layer view', el('h1', '', title), body);
  document.body.dataset.view = name;
  return open({ node, isView: true, onClose: () => { document.body.dataset.view = ''; onClose?.(); } });
}

// ---- Sheets ----

export function openSheet(card, { onEnter, onCancel, onClose, keepOnMiss = false }) {
  const node = el('div', 'layer dim', card);
  const layer = { node, onEnter, onEscape: onCancel, onClose };
  // A form stays: a click beside it must not throw away what was typed
  if (!keepOnMiss) node.addEventListener('pointerdown', event => { if (event.target === node) onCancel(); });
  return open(layer);
}

export function sheetButtons(cancelText, onCancel, main) {
  const row = el('div', 'buttons');
  if (cancelText) row.append(button('pill outline', cancelText, onCancel));
  row.append(main);
  return row;
}

/** Asks a question. Resolves to true or false. Without a cancel text it is a plain notice. */
export function ask({ title, message, ok = 'OK', danger = false, cancel = 'Cancel' }) {
  return new Promise(resolve => {
    const finish = answer => { close(layer); resolve(answer); };
    const main = button(`pill main ${danger ? 'danger' : 'primary'}`, ok, () => finish(true));
    const card = el('div', 'sheet', el('h2', '', title), el('p', '', message), sheetButtons(cancel, () => finish(false), main));
    const layer = openSheet(card, { onEnter: () => finish(true), onCancel: () => finish(false) });
  });
}

/** Asks for a short text. Resolves to the text, or null if canceled. */
export function askText({ title, label, value = '', ok }) {
  return new Promise(resolve => {
    const input = Object.assign(el('input', 'box'), { type: 'text', value, maxLength: 32, spellcheck: false });
    const error = el('div', 'error');
    const finish = answer => { close(layer); resolve(answer); };
    const save = () => {
      const text = input.value.trim();
      if (text) finish(text);
      else { error.textContent = 'Type a name first.'; input.focus(); }
    };
    const card = el('div', 'sheet', el('h2', '', title), el('label', '', label), input, error,
      sheetButtons('Cancel', () => finish(null), button('pill main primary', ok, save)));
    const layer = openSheet(card, { onEnter: save, onCancel: () => finish(null) });
    input.focus();
    input.select();
  });
}

const RESET_SECONDS = 5;

export function askReset() {
  return new Promise(resolve => {
    let left = RESET_SECONDS;
    const main = button('pill main danger', `Reset in ${left}`, () => finish(true));
    main.disabled = true;
    const timer = setInterval(() => {
      left -= 1;
      main.textContent = left > 0 ? `Reset in ${left}` : 'Reset everything';
      main.disabled = left > 0;
      if (left <= 0) clearInterval(timer);
    }, 1000);
    const finish = answer => { clearInterval(timer); close(layer); resolve(answer); };
    const card = el('div', 'sheet', el('h2', '', 'Reset everything?'),
      el('p', '', 'This deletes every saved account and password, your folders and your settings on this PC. Your Riot accounts are not affected, and your shortcuts stay.'),
      el('div', 'wait', el('i', 'run')), sheetButtons('Cancel', () => finish(false), main));
    const layer = openSheet(card, { onEnter: () => { if (left <= 0) finish(true); }, onCancel: () => finish(false) });
  });
}

// ---- Menus ----

const EDGE = 8;

/** Items are { text, run, checked, danger } or '-' for a separator. The anchor is a box on the page. */
export function openMenu(items, anchor, { width = 236, alignRight = false, onClose } = {}) {
  const menu = el('div', 'menu');
  menu.style.width = `${width}px`;
  const node = el('div', 'layer menus', menu);
  const layer = { node, onClose, isMenu: true };
  for (const item of items) {
    if (item === '-') { menu.append(el('hr')); continue; }
    const row = button(item.danger ? 'danger' : '', el('span', '', item.text), () => { close(layer); item.run(); });
    if (item.checked) row.append(icon('check'));
    menu.append(row);
  }
  node.addEventListener('pointerdown', event => { if (event.target === node) close(layer); });
  node.addEventListener('contextmenu', event => { if (event.target === node) close(layer); });
  open(layer);
  const x = alignRight ? anchor.right - width : anchor.left;
  const fitsBelow = anchor.bottom + 4 + menu.offsetHeight <= innerHeight - EDGE;
  const y = fitsBelow ? anchor.bottom + 4 : anchor.top - 4 - menu.offsetHeight;
  menu.style.left = `${Math.max(EDGE, Math.min(x, innerWidth - width - EDGE))}px`;
  menu.style.top = `${Math.max(EDGE, Math.min(y, innerHeight - menu.offsetHeight - EDGE))}px`;
  requestAnimationFrame(() => requestAnimationFrame(() => menu.classList.add('on')));
  const closeFaded = layer.onClose;
  layer.onClose = () => { menu.classList.remove('on'); closeFaded?.(); };
  return layer;
}

// ---- Tooltips ----

const TIP_MS = 900;
let tipTimer = 0;
let tipOwner = null;

export function hideTip() {
  clearTimeout(tipTimer);
  $('tip').classList.remove('on');
}

export function startTips() {
  document.addEventListener('pointerover', event => {
    const owner = event.target.closest?.('[data-tip]') ?? null;
    if (owner === tipOwner) return;
    tipOwner = owner;
    hideTip();
    if (owner) tipTimer = setTimeout(() => showTip(owner), TIP_MS);
  });
  document.addEventListener('pointerdown', hideTip);
}

function showTip(owner) {
  if (!owner.isConnected || hasLayer()) return;
  const tip = $('tip');
  tip.textContent = owner.dataset.tip;
  const box = owner.getBoundingClientRect();
  const x = box.left + (box.width - tip.offsetWidth) / 2;
  tip.style.transform = `translate(${Math.round(Math.max(EDGE, Math.min(x, innerWidth - tip.offsetWidth - EDGE)))}px, ${Math.round(box.bottom + 7)}px)`;
  tip.classList.add('on');
}
