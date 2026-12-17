// Dragging an account between others, or onto a folder, in the list or in the sidebar.
import { $, post, state, el, findAccount, folderOf, setStatus } from './core.js';
import { hasLayer } from './layers.js';
import { newFolder } from './actions.js';
import { searchText } from './header.js';
import { GAP, rows, renderList, nodeOf, scrollBy, refreshSpot } from './list.js';

const LIFT_PX = 6, EDGE_ZONE = 50, MAX_EDGE_SPEED = 18, SIDE_SLACK = 20;
// The nearest line of cards wins first, then the nearest gap in it
const LINE_WEIGHT = 100;
let drag = null;

export const isDragging = () => Boolean(drag?.ghost);

function lift(event) {
  const source = nodeOf(drag.id);
  const box = source.getBoundingClientRect();
  drag.grab = { x: drag.x - box.left, y: drag.y - box.top };
  drag.ghost = source.cloneNode(true);
  drag.ghost.classList.remove('row');
  drag.ghost.classList.add('ghost', 'hot');
  drag.ghost.style.width = `${box.width}px`;
  drag.line = el('div', 'insert');
  drag.hole = el('div', 'row hole');
  renderList({ drag: true });
  nodeOf(drag.id).classList.add('lifted');
  const own = rows.find(row => row.key === drag.id);
  drag.hole.style.width = `${own.w}px`;
  drag.hole.style.transform = `translate(${own.x}px, ${own.y}px)`;
  $('rows').append(drag.hole, drag.line);
  document.body.append(drag.ghost);
  setStatus('Drop it between accounts to reorder, or on a folder to move it there.');
  refreshSpot();
  move(event);
  requestAnimationFrame(edgeScroll);
}

/** Where a drop at this point would go: { folder, node }, { isNew, node } or { folder, before, x, y }. */
function targetAt(x, y) {
  const over = document.elementFromPoint(x, y);
  const tab = over?.closest('.tab');
  if (tab?.classList.contains('new')) return { isNew: true, node: tab };
  if (tab) return tab.dataset.folder === undefined ? null : { folder: tab.dataset.folder, node: tab };

  const list = $('list').getBoundingClientRect();
  if (x < list.left - SIDE_SLACK || x > list.right + SIDE_SLACK || y < list.top || y > list.bottom) return null;
  const at = y - list.top + $('list').scrollTop;
  const spot = rows.find(row => (row.kind === 'head' || row.kind === 'drop') && at >= row.y && at < row.y + row.h);
  if (spot) return { folder: spot.folder, node: nodeOf(spot.key) };
  if (searchText()) return null;

  const others = rows.filter(row => row.kind === 'card' && row.key !== drag.id);
  const across = x - $('rows').getBoundingClientRect().left;
  const gaps = others.flatMap((row, i) => {
    const next = others[i + 1];
    return [
      { folder: row.folder, before: row.key, x: row.x - GAP / 2, y: row.y },
      { folder: row.folder, before: next?.folder === row.folder ? next.key : '', x: row.x + row.w + GAP / 2, y: row.y }
    ].map(gap => ({ ...gap, away: Math.abs(at - row.y - row.h / 2) * LINE_WEIGHT + Math.abs(across - gap.x) }));
  });
  return gaps.reduce((best, gap) => (!best || gap.away < best.away ? gap : best), null);
}

function move(event) {
  drag.x = event.clientX;
  drag.y = event.clientY;
  drag.ghost.style.transform = `translate(${drag.x - drag.grab.x}px, ${drag.y - drag.grab.y}px)`;
  aim();
}

function aim() {
  const next = targetAt(drag.x, drag.y);
  drag.target?.node?.classList.remove('target');
  drag.target = next;
  next?.node?.classList.add('target');
  const isGap = next?.y !== undefined;
  drag.line.classList.toggle('on', isGap);
  if (isGap) drag.line.style.transform = `translate(${next.x}px, ${next.y}px)`;
}

function edgeScroll() {
  if (!isDragging()) return;
  const list = $('list').getBoundingClientRect();
  const above = list.top + EDGE_ZONE - drag.y;
  const below = drag.y - (list.bottom - EDGE_ZONE);
  const push = Math.max(above, below);
  if (push > 0 && drag.y > list.top - EDGE_ZONE && drag.y < list.bottom + EDGE_ZONE) {
    scrollBy(Math.sign(below - above) * Math.min(MAX_EDGE_SPEED, push / EDGE_ZONE * MAX_EDGE_SPEED));
    aim();
  }
  requestAnimationFrame(edgeScroll);
}

function drop({ id, target }) {
  const account = findAccount(id);
  if (!account || !target) return;
  if (target.isNew) { newFolder({ account: id }); return; }
  const reorder = target.y !== undefined;
  if (!reorder && target.folder === folderOf(account)) return;
  post('placeAccount', { id, folder: target.folder, before: target.before ?? '', reorder });
}

/** Ends the drag. A null target puts the card back. */
function finish(isDrop) {
  const ended = drag;
  drag = null;
  if (!ended?.ghost) return;
  ended.target?.node?.classList.remove('target');
  for (const node of [ended.ghost, ended.line, ended.hole]) node.remove();
  nodeOf(ended.id)?.classList.remove('lifted');
  setStatus('');
  renderList({ drag: false });
  if (isDrop) drop(ended);
  document.dispatchEvent(new Event('dragend-riftkey'));
}

export const cancelDrag = () => finish(false);

export function startDrag() {
  $('rows').addEventListener('pointerdown', event => {
    const card = event.target.closest('.card');
    if (event.button !== 0 || !card || event.target.closest('button') || state.busy || hasLayer()) return;
    drag = { id: card.dataset.id, x: event.clientX, y: event.clientY };
  });
  document.addEventListener('pointermove', event => {
    if (!drag) return;
    if (!(event.buttons & 1)) { finish(false); return; }
    if (drag.ghost) move(event);
    else if (Math.hypot(event.clientX - drag.x, event.clientY - drag.y) > LIFT_PX && nodeOf(drag.id)) lift(event);
  });
  document.addEventListener('pointerup', () => finish(true));
  document.addEventListener('pointercancel', () => finish(false));
}
