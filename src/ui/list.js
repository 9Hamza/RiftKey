// The list of folders and accounts, the spotlight and smooth scrolling.
import { $, post, state, el, button, icon, nameOf, lastUsed, accountsIn, folderOf, ago } from './core.js';
import { hasLayer, topLayer } from './layers.js';
import { accountMenu, folderMenu } from './actions.js';
import { selectedFilter, searchText, NO_FOLDER } from './header.js';

const CARD = 140, DROP = 66, HEAD = 34, HEAD_SPACE = 14, HEAD_GAP = 4, MIN_CARD = 400, MIN_COLUMNS = 2;
export const GAP = 12;
const folded = new Set();
const nodes = new Map();
export let rows = [];
let dragging = false;

// ---- What is in the list ----

const card = account => ({ key: account.id, kind: 'card', account, folder: folderOf(account), h: CARD });
const message = (key, text, title) => ({ key, kind: 'empty', text, title, h: title ? 300 : 90 });

export function matches() {
  const text = searchText();
  return state.accounts.filter(a => [a.label, a.username, a.riotId].some(value => value.toLowerCase().includes(text)));
}

function sections() {
  const groups = state.folders.map(f => [f.id, f.name]);
  const loose = accountsIn('');
  const list = [];
  for (const [id, name] of loose.length ? [...groups, ['', 'No folder']] : groups) {
    const accounts = accountsIn(id);
    list.push({ key: `head ${id}`, kind: 'head', folder: id, name, count: accounts.length, h: HEAD });
    if (folded.has(id)) continue;
    if (accounts.length) list.push(...accounts.map(card));
    else list.push({ key: `drop ${id}`, kind: 'drop', folder: id, text: 'Empty. Drag accounts here.', h: DROP });
  }
  if (dragging && !loose.length) list.push({ key: 'drop out', kind: 'drop', folder: '', text: 'Drop here to take it out of its folder', h: DROP });
  return list;
}

function build() {
  if (!state.accounts.length && !state.folders.length) return [message('none', 'Press Add account to save your first one.', 'No accounts yet')];
  if (searchText()) {
    const found = matches();
    return found.length ? found.map(card) : [message('nomatch', `No accounts match "${$('searchInput').value.trim()}".`)];
  }
  if (!state.folders.length) return state.accounts.map(card);
  const filter = selectedFilter();
  if (filter === 'all') return sections();
  const accounts = accountsIn(filter === NO_FOLDER ? '' : filter);
  return accounts.length ? accounts.map(card)
    : [message('bare', 'Nothing in this folder yet. Drag an account onto its name on the left, or use Move to folder in the account menu.')];
}

/** Cards fill as many columns as fit. Everything else takes a whole line. */
function place(list) {
  const width = $('rows').clientWidth;
  const columns = Math.max(MIN_COLUMNS, Math.floor((width + GAP) / (MIN_CARD + GAP)));
  const w = (width - (columns - 1) * GAP) / columns;
  let y = 0;
  let column = 0;
  return list.map((row, i) => {
    if (row.kind === 'card') {
      const placed = { ...row, x: column * (w + GAP), y, w };
      column = (column + 1) % columns;
      if (!column) y += CARD + GAP;
      return placed;
    }
    if (column) y += CARD + GAP;
    column = 0;
    if (row.kind === 'head' && i > 0) y += HEAD_SPACE;
    const placed = { ...row, x: 0, y, w: width };
    y += row.h + (row.kind === 'head' ? HEAD_GAP : GAP);
    return placed;
  });
}

// ---- Drawing a row ----

function splitName(account) {
  const at = account.label ? -1 : account.riotId.indexOf('#');
  return at < 0 ? [nameOf(account)] : [account.riotId.slice(0, at), el('small', '', account.riotId.slice(at))];
}

// ---- Ranks ----

const EMBLEMS = 'https://raw.communitydragon.org/latest/plugins/rcp-fe-lol-shared-components/global/default/';
const NO_DIVISION = ['master', 'grandmaster', 'challenger'];
const DIVISIONS = ['', 'I', 'II', 'III', 'IV'];
const capital = text => text[0].toUpperCase() + text.slice(1);

function emblem(tier) {
  const img = el('img');
  img.alt = '';
  img.draggable = false;
  img.addEventListener('error', () => { img.style.visibility = 'hidden'; });
  img.src = `${EMBLEMS}${tier}.png`;
  return img;
}

function queue(label, rank) {
  if (!rank) return el('div', 'rank none', emblem('unranked'), el('div', '', el('em', '', label), el('b', '', 'Unranked'), el('small', '', 'No rank this season')));
  const games = rank.wins + rank.losses;
  const division = NO_DIVISION.includes(rank.tier) ? '' : ` ${DIVISIONS[rank.division] ?? ''}`;
  const record = games ? `${games} games  ·  ${Math.round(100 * rank.wins / games)}% win rate` : 'No games yet';
  return el('div', 'rank', emblem(rank.tier), el('div', '',
    el('em', '', label), el('b', '', capital(rank.tier) + division, el('span', '', `${rank.points} LP`)), el('small', '', record)));
}

function ranksOf(account) {
  if (!account.riotId) return el('div', 'ranks note', icon('info'), 'Sign in once to load its rank.');
  const { ranks } = account;
  if (!ranks) return el('div', 'ranks note', icon('info'), state.ranks.busy ? 'Loading its rank' : 'Rank not loaded yet. Press Refresh ranks.');
  const node = el('div', 'ranks', queue('Solo/Duo', ranks.solo), queue('Flex', ranks.flex));
  node.dataset.tip = `Updated ${ago(ranks.updatedAt)}${ranks.source ? `, from ${ranks.source}` : ''}`;
  return node;
}

// ---- Signing in ----

const GO_MS = 470, GO_RESET_MS = 1600;
let going = false;

/** Lets the press play out, then hands over to C#. */
function signIn(node, id) {
  if (going) return;
  going = true;
  node.classList.add('going');
  setTimeout(() => post('signIn', { id }), GO_MS);
  setTimeout(() => { going = false; node.classList.remove('going'); }, GO_RESET_MS);
}

function drawCard(row) {
  const { account } = row;
  const active = state.active === account.id;
  const info = [account.label && account.riotId, account.server, lastUsed(account.lastUsed)].filter(Boolean).join('  ·  ');
  const node = el('div', `row card${active ? ' active' : ''}`,
    el('span', 'grip', icon('grip')), el('div', 'name', ...splitName(account)), el('div', 'info', info), ranksOf(account), el('i', 'fill'));
  if (active) node.append(el('span', 'in', icon('check'), 'Signed in'));
  else node.append(button('go', el('span', '', 'Sign in'), () => signIn(node, account.id)));
  node.querySelector('.go')?.append(el('i'));
  const more = button('dots', icon('dots'), () => menuFrom(more, options => accountMenu(account.id, more.getBoundingClientRect(), options), node), 'More');
  node.append(more);
  node.dataset.id = account.id;
  node.addEventListener('dblclick', event => {
    if (!active && !event.target.closest('button')) signIn(node, account.id);
  });
  node.addEventListener('contextmenu', event => menuAt(event, options => accountMenu(account.id, pointBox(event), options), node));
  return node;
}

function drawHead(row) {
  const isFolded = folded.has(row.folder);
  const more = button('dots', icon('dots'), event => {
    event.stopPropagation();
    menuFrom(more, options => folderMenu(row.folder, more.getBoundingClientRect(), options));
  }, 'Folder options');
  const node = el('div', `row folder${isFolded ? ' folded' : ''}`, el('h3', '', row.name),
    isFolded ? el('span', 'count', String(row.count)) : null, icon('chevron'), el('span', 'rule'), more);
  node.dataset.folder = row.folder;
  node.addEventListener('click', () => {
    if (isFolded) folded.delete(row.folder); else folded.add(row.folder);
    renderList();
  });
  node.addEventListener('contextmenu', event => folderMenu(row.folder, pointBox(event)));
  return node;
}

function draw(row) {
  if (row.kind === 'card') return drawCard(row);
  if (row.kind === 'head') return drawHead(row);
  if (row.kind === 'drop') {
    const node = el('div', 'row drop', row.text);
    node.dataset.folder = row.folder;
    return node;
  }
  return el('div', `row empty${row.title ? ' first' : ''}`, row.title ? el('h2', '', row.title) : null, row.text);
}

const at = (row, below = 0) => `translate(${row.x}px, ${row.y + below}px)`;

const signatureOf = row => JSON.stringify([row.kind, row.account, row.name, row.count, row.text, row.account && state.active === row.key,
  folded.has(row.folder) && row.kind === 'head', row.account && lastUsed(row.account.lastUsed),
  row.account && (row.account.ranks ? ago(row.account.ranks.updatedAt) : state.ranks.busy)]);

/** Rows keep their elements, so they glide to new places. Set dragging to show the extra drop row. */
export function renderList({ drag = dragging, still = false } = {}) {
  dragging = drag;
  rows = place(build());
  const holder = $('rows');
  holder.classList.toggle('still', still);
  const keep = new Set(rows.map(row => row.key));
  for (const [key, entry] of nodes) {
    if (keep.has(key)) continue;
    entry.node.remove();
    nodes.delete(key);
  }
  const fresh = [];
  for (const row of rows) {
    const signature = signatureOf(row);
    const known = nodes.get(row.key);
    let node = known?.node;
    if (!known || known.signature !== signature) {
      node = draw(row);
      if (known) known.node.replaceWith(node);
      else { node.classList.add('fresh'); fresh.push([node, row]); }
      nodes.set(row.key, { node, signature });
    }
    if (!node.isConnected) holder.append(node);
    node.style.width = `${row.w}px`;
    node.style.transform = at(row, known || still ? 0 : 12);
  }
  // Reading a size makes the browser settle the starting positions before they ease to the real ones
  void holder.offsetHeight;
  for (const [node, row] of fresh) {
    node.classList.remove('fresh');
    node.style.transform = at(row);
  }
  const last = rows[rows.length - 1];
  holder.style.height = `${last ? last.y + last.h : 0}px`;
  scrollTo(target);
  updateEdges();
  aimSpot();
}

export const nodeOf = key => nodes.get(key)?.node;

// ---- Menus opened from a row ----

const pointBox = event => ({ left: event.clientX, right: event.clientX, top: event.clientY, bottom: event.clientY });

function menuFrom(source, show, cardNode) {
  source.classList.add('open');
  pinned = cardNode ?? null;
  show({ alignRight: true, onClose: () => { source.classList.remove('open'); unpin(); } });
}

function menuAt(event, show, cardNode) {
  pinned = cardNode;
  show({ onClose: unpin });
}

// ---- The card under the pointer ----

let hot = null;
let pinned = null;

function unpin() {
  pinned = null;
  setTimeout(() => aimSpot(), 0);
}

function setHot(node) {
  if (node === hot) return;
  hot?.classList.remove('hot');
  hot = node;
  hot?.classList.add('hot');
}

/** Marks it with its red name and edge. Nothing else on the page changes. */
function aimSpot() {
  const blocked = dragging || state.busy || (hasLayer() && !(pinned && topLayer().isMenu));
  setHot(blocked ? null : pinned ?? hovered());
}

let pointer = { x: -1, y: -1 };
const hovered = () => {
  const node = document.elementFromPoint(pointer.x, pointer.y)?.closest?.('.card:not(.ghost)') ?? null;
  return node?.isConnected ? node : null;
};

export const refreshSpot = aimSpot;

// ---- Scrolling ----

const WHEEL_STEP = 72;
let target = 0;
let scrolling = false;

const maxScroll = () => Math.max(0, $('rows').offsetHeight - $('list').clientHeight);

export function scrollTo(y) {
  target = Math.max(0, Math.min(maxScroll(), y));
  if (scrolling || Math.abs($('list').scrollTop - target) < .5) return;
  scrolling = true;
  let before = performance.now();
  const step = now => {
    const list = $('list');
    const left = target - list.scrollTop;
    const ease = 1 - Math.exp(-(now - before) / 55);
    before = now;
    const arrived = Math.abs(left) < 1;
    list.scrollTop = arrived ? target : list.scrollTop + Math.sign(left) * Math.max(Math.abs(left) * ease, 1);
    updateEdges();
    aimSpot();
    scrolling = !arrived;
    if (scrolling) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

export const scrollBy = dy => scrollTo(target + dy);

const FADE = 22;

function updateEdges() {
  const list = $('list');
  const max = maxScroll();
  const top = Math.min(FADE, list.scrollTop);
  const bottom = Math.min(FADE, Math.max(0, max - list.scrollTop));
  list.style.maskImage = max ? `linear-gradient(transparent, #000 ${top}px, #000 calc(100% - ${bottom}px), transparent)` : 'none';
}

export function startList() {
  // Dragging the scroll bar moves the list without asking scrollTo
  $('list').addEventListener('scroll', () => {
    if (scrolling) return;
    target = $('list').scrollTop;
    updateEdges();
    aimSpot();
  });
  let width = 0;
  new ResizeObserver(() => {
    const now = $('rows').clientWidth;
    if (now !== width && rows.length) renderList({ still: true });
    else updateEdges();
    width = now;
  }).observe($('list'));
  $('list').addEventListener('wheel', event => {
    event.preventDefault();
    if (!hasLayer()) scrollBy(Math.sign(event.deltaY) * Math.min(WHEEL_STEP, Math.abs(event.deltaY)));
  }, { passive: false });
  document.addEventListener('pointermove', event => {
    pointer = { x: event.clientX, y: event.clientY };
    aimSpot();
  });
  document.documentElement.addEventListener('pointerleave', () => {
    pointer = { x: -1, y: -1 };
    aimSpot();
  });
}
