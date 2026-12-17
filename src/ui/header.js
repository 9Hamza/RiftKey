// The sidebar's folders, and the search box above the list.
import { $, post, state, el, button, icon, accountsIn } from './core.js';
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
  if (hadText) onChange(true);
}

export function startHeader({ onAdd, onSettings }) {
  $('search').prepend(icon('search'));
  $('searchClear').append(icon('close'));
  $('addButton').prepend(icon('plus'));
  $('settingsButton').prepend(icon('gear'));
  $('addButton').addEventListener('click', onAdd);
  $('settingsButton').addEventListener('click', onSettings);
  $('searchClear').addEventListener('click', closeSearch);
  $('searchInput').addEventListener('input', () => onChange(true));
}
