// The sidebar's folders, and the search box above the list.
import { $, post, state, el, button, icon, accountsIn, ago } from './core.js';
import { closeAll } from './layers.js';
import { folderMenu, newFolder } from './actions.js';

export const NO_FOLDER = 'none';

let onChange = () => {};
export const onHeaderChange = run => { onChange = run; };

// ---- Folders ----

export function selectedFilter() {
  const { filter, folders } = state;
  if (filter === NO_FOLDER) return folders.length && accountsIn('').length ? NO_FOLDER : 'all';
  return folders.some(f => f.id === filter) ? filter : 'all';
}

/** The folder new accounts start in: the selected one. */
export const selectedFolder = () => {
  const filter = selectedFilter();
  return filter === 'all' || filter === NO_FOLDER ? '' : filter;
};

function tab({ key, text, count, folder }) {
  const node = button('nav tab', icon(folder === undefined ? 'user' : 'folder'), () => {
    closeAll();
    state.filter = key;
    post('setFilter', { filter: key });
    renderTabs();
    $('searchInput').value = '';
    onChange(true);
  });
  node.append(el('span', '', text), el('em', '', String(count)));
  node.title = text;
  node.tabIndex = -1;
  node.dataset.key = key;
  node.setAttribute('role', 'tab');
  if (folder !== undefined) {
    node.dataset.folder = folder;
    node.addEventListener('contextmenu', event =>
      folderMenu(folder, { left: event.clientX, right: event.clientX, top: event.clientY, bottom: event.clientY }));
  }
  return node;
}

let drawn = '';

export function renderTabs() {
  const loose = accountsIn('').length;
  const tabs = [
    { key: 'all', text: 'All accounts', count: state.accounts.length },
    ...state.folders.map(f => ({ key: f.id, text: f.name, count: accountsIn(f.id).length, folder: f.id })),
    ...(state.folders.length && loose ? [{ key: NO_FOLDER, text: 'No folder', count: loose, folder: '' }] : [])
  ];
  if (JSON.stringify(tabs) !== drawn) {
    drawn = JSON.stringify(tabs);
    const add = button('nav tab new', icon('folderPlus'), () => newFolder());
    add.append(el('span', '', 'New folder'));
    add.tabIndex = -1;
    $('tabs').replaceChildren(...tabs.map(tab), add);
  }
  const selected = selectedFilter();
  for (const node of $('tabs').querySelectorAll('[role=tab]')) node.setAttribute('aria-selected', node.dataset.key === selected);
}

// ---- Search ----

export const searchText = () => $('searchInput').value.trim().toLowerCase();
export const isSearching = () => document.activeElement === $('searchInput');

/** Puts the cursor in the box. A first letter replaces what was there. */
export function openSearch(firstLetter = '') {
  const input = $('searchInput');
  $('search').classList.add('open');
  if (firstLetter) input.value = firstLetter;
  input.focus();
  if (!firstLetter) input.select();
  onChange(true);
}

export function closeSearch() {
  const input = $('searchInput');
  const hadText = input.value !== '';
  input.value = '';
  input.blur();
  $('search').classList.remove('open');
  if (hadText) onChange(true);
}

// ---- Ranks and the client ----

/** The oldest rank on show, so the line never claims more than is true. */
function ranksAge() {
  const times = state.accounts.map(a => a.ranks?.updatedAt).filter(Boolean).sort();
  return times.length ? `Ranks updated ${ago(times[0])}` : '';
}

export function renderTools() {
  const { busy, done, total } = state.ranks;
  const refresh = $('refreshButton');
  refresh.classList.toggle('working', busy);
  refresh.disabled = busy;
  refresh.lastElementChild.textContent = busy ? `Refreshing ${Math.min(done + 1, total)} of ${total}` : 'Refresh ranks';
  $('ranksAge').textContent = busy ? '' : ranksAge();
}

export function startHeader({ onAdd, onSettings }) {
  $('searchButton').append(icon('search'));
  $('searchButton').addEventListener('click', () => openSearch());
  // Left empty, it folds back into its icon
  $('searchInput').addEventListener('blur', () => { if (!$('searchInput').value) $('search').classList.remove('open'); });
  $('refreshButton').prepend(icon('refresh'));
  $('refreshButton').addEventListener('click', () => post('refreshRanks'));
  $('resetButton').prepend(icon('power'));
  $('resetButton').addEventListener('click', () => post('restart'));
  setInterval(renderTools, 60000);
  $('searchClear').append(icon('close'));
  $('addButton').prepend(icon('plus'));
  $('settingsButton').prepend(icon('gear'));
  $('addButton').addEventListener('click', onAdd);
  $('settingsButton').addEventListener('click', onSettings);
  $('searchClear').addEventListener('click', closeSearch);
  $('searchInput').addEventListener('input', () => onChange(true));
}
