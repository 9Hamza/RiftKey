// Add account and Edit account.
import { post, state, el, button, icon, findFolder, folderOf, SERVERS } from './core.js';
import { openSheet, sheetButtons, openMenu, close } from './layers.js';
import { newFolder, removeAccount } from './actions.js';

let waitingForPassword = null;

/** C# answers here after getPassword. */
export function receivePassword({ id, password }) {
  if (waitingForPassword?.id === id) waitingForPassword.fill(password);
  waitingForPassword = null;
}

function field(label, control, className = '') {
  const node = el('div', `field ${className}`, el('label', '', label), control);
  control.setAttribute('aria-label', label);
  return node;
}

function textBox(value, type = 'text') {
  return Object.assign(el('input', 'box'), { type, value, maxLength: 256, spellcheck: false, autocomplete: 'off' });
}

/** A box that opens a menu of [value, text] choices. */
function select(value, choices, onExtra) {
  const text = el('span');
  const node = button('box select', text, () => {
    const box = node.getBoundingClientRect();
    node.classList.add('open');
    const items = choices().map(([key, label]) => ({ text: label, checked: key === node.value, run: () => pick(key) }));
    openMenu([...items, ...(onExtra ? ['-', onExtra(pick)] : [])], box,
      { width: Math.max(box.width, 232), onClose: () => node.classList.remove('open') });
  });
  const pick = (key, label) => {
    node.value = key;
    text.textContent = label ?? choices().find(([k]) => k === key)?.[1] ?? '';
  };
  node.append(icon('chevron'));
  pick(value);
  return node;
}

export function openAccountPage(account, folderId = '') {
  const isNew = !account;
  const label = textBox(account?.label ?? '');
  const username = textBox(account?.username ?? '');
  const password = textBox('', 'password');
  const error = el('div', 'error');
  const server = select(account?.server || 'NA', () => SERVERS.map(([code, name]) => [code, `${code}  ${name}`]));
  const folder = select(isNew ? findFolder(folderId)?.id ?? '' : folderOf(account),
    () => [['', 'No folder'], ...state.folders.map(f => [f.id, f.name])],
    pick => ({ text: 'New folder', run: async () => {
      const made = await newFolder({ quiet: true });
      if (made) pick(made.id, made.name);
    } }));

  const fail = (message, box) => { error.textContent = message; box.focus(); };
  const save = () => {
    if (!username.value.trim()) return fail('Enter the Riot username.', username);
    if (!password.value) return fail('Enter the password.', password);
    post('saveAccount', {
      id: account?.id ?? '', label: label.value, username: username.value, password: password.value,
      server: server.value, folder: folder.value
    });
    close(page);
  };

  const trash = isNew ? null : button('icon corner danger', icon('trash'), async () => {
    if (await removeAccount(account)) close(page);
  });
  trash?.setAttribute('aria-label', 'Remove account');
  const optional = el('span', 'side', 'Optional');
  const show = button('side', 'Show', () => {
    const hidden = password.type === 'password';
    password.type = hidden ? 'text' : 'password';
    show.textContent = hidden ? 'Hide' : 'Show';
  });
  const labelField = field('Display name', label, 'full');
  const passwordField = field('Password', password);
  labelField.append(optional);
  passwordField.append(show);
  const card = el('div', 'sheet form', el('h2', '', isNew ? 'Add account' : 'Edit account'), trash,
    el('div', 'fields', labelField, field('Riot username', username), passwordField, field('Server', server), field('Folder', folder, 'folder-field')),
    el('p', 'note', 'Your password is encrypted so only your Windows user on this PC can read it.'),
    el('p', 'note', isNew ? 'Ranks show up after you sign in to this account once. That is when RiftKey learns its Riot ID.' : account.riotId ? '' : 'Sign in to this account once to load its rank.'), error,
    sheetButtons('Cancel', () => close(page), button('pill main primary', isNew ? 'Save account' : 'Save', save)));
  const page = openSheet(card, {
    onEnter: save, onCancel: () => close(page), keepOnMiss: true,
    onClose: () => { password.value = ''; waitingForPassword = null; }
  });

  if (isNew) label.focus();
  else {
    waitingForPassword = { id: account.id, fill: text => { if (!password.value) password.value = text; password.select(); } };
    post('getPassword', { id: account.id });
    password.focus();
  }
}
