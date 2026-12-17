// Menus and questions about accounts and folders, used by the list, the tabs and the pages.
import { post, state, nameOf, findAccount, findFolder, folderOf } from './core.js';
import { ask, askText, openMenu } from './layers.js';
import { openAccountPage } from './account-page.js';

export async function newFolder({ account = '', quiet = false } = {}) {
  const name = await askText({ title: 'New folder', label: 'Folder name', ok: 'Create' });
  if (!name) return null;
  const id = crypto.randomUUID();
  post('addFolder', { id, name, account, quiet });
  return { id, name };
}

export async function renameFolder(folder) {
  const name = await askText({ title: 'Rename folder', label: 'Folder name', value: folder.name, ok: 'Save' });
  if (name) post('renameFolder', { id: folder.id, name });
}

export async function deleteFolder(folder) {
  const yes = await ask({
    title: `Delete ${folder.name}`, message: 'The accounts inside stay saved and move out of the folder.', ok: 'Delete', danger: true
  });
  if (yes) post('deleteFolder', { id: folder.id });
}

export async function removeAccount(account) {
  const yes = await ask({
    title: `Remove ${nameOf(account)}`,
    message: 'Its saved username and password are deleted from this PC. Your Riot account is not affected.',
    ok: 'Remove', danger: true
  });
  if (yes) post('removeAccount', { id: account.id });
  return yes;
}

function moveMenu(account, anchor, options) {
  const current = folderOf(account);
  openMenu(state.folders.map(folder => ({
    text: folder.name, checked: folder.id === current,
    run: () => { if (folder.id !== current) post('placeAccount', { id: account.id, folder: folder.id }); }
  })), anchor, options);
}

export function accountMenu(id, anchor, options) {
  const account = findAccount(id);
  if (!account) return;
  const signedIn = state.active === id;
  const items = [
    { text: 'Edit', run: () => openAccountPage(account) },
    state.folders.length
      ? { text: 'Move to folder', run: () => moveMenu(account, anchor, options) }
      : { text: 'Move to a new folder', run: () => newFolder({ account: id }) },
    folderOf(account) && { text: 'Remove from folder', run: () => post('placeAccount', { id, folder: '' }) },
    account.riotId && { text: 'Copy Riot ID', run: () => post('copyRiotId', { id }) },
    signedIn && { text: 'Restart client', run: () => post('restart') },
    signedIn && { text: 'Sign out', run: () => post('signOut') },
    '-',
    { text: 'Remove', danger: true, run: () => removeAccount(account) }
  ];
  openMenu(items.filter(Boolean), anchor, options);
}

export function folderMenu(id, anchor, options) {
  const folder = findFolder(id);
  const add = { text: 'Add an account here', run: () => openAccountPage(null, id) };
  openMenu(folder ? [
    add, { text: 'Rename folder', run: () => renameFolder(folder) }, '-',
    { text: 'Delete folder', danger: true, run: () => deleteFolder(folder) }
  ] : [add], anchor, options);
}
