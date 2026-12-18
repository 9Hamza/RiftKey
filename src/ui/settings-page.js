// Settings, and the welcome screen that shares its rows.
import { $, post, state, el, button, icon, accountsIn } from './core.js';
import { openView, askReset, close } from './layers.js';
import { newFolder, renameFolder, deleteFolder } from './actions.js';
import { openAccountPage } from './account-page.js';

const FADE_MS = 160;
let open = null;

const line = (title, detail, ...controls) => {
  const small = el('small', '', detail);
  small.title = detail;
  return el('div', 'line', el('div', '', el('b', '', title), small), ...controls);
};

const group = (label, ...lines) => el('section', '', el('div', 'group-label', label), el('div', 'group', ...lines));

function toggle(label, on, onChange) {
  const node = button('switch', '', () => {
    const next = node.getAttribute('aria-checked') !== 'true';
    node.setAttribute('aria-checked', next);
    onChange(next);
  });
  node.setAttribute('role', 'switch');
  node.setAttribute('aria-label', label);
  node.setAttribute('aria-checked', Boolean(on));
  return node;
}

const setting = (key, title, detail) =>
  line(title, detail, toggle(title, state[key], on => post('setSetting', { key, on })));

const iconButton = (name, label, run, extra = '') => {
  const node = button(`icon ${extra}`, icon(name), run);
  node.setAttribute('aria-label', label);
  return node;
};

function folderLine(folder) {
  const count = accountsIn(folder.id).length;
  return line(folder.name, count === 1 ? '1 account' : `${count} accounts`,
    iconButton('pencil', `Rename ${folder.name}`, () => renameFolder(folder)),
    iconButton('trash', `Delete ${folder.name}`, () => deleteFolder(folder), 'danger'));
}

function content() {
  const shortcut = (which, title, detail, on) =>
    line(title, detail, toggle(title, on, value => post('setShortcut', { which, on: value })));
  return el('div', 'body', el('div', '',
    group('Signing in',
      setting('autoPlay', 'Start League for me', 'Presses Play once you are signed in.'),
      setting('closeAfterSignIn', 'Close RiftKey when done', 'Hides it in the tray next to the clock once you are in.')),
    group('Windows',
      setting('startWithWindows', 'Start with Windows', 'Opens quietly in the tray when you turn on your PC.')),
    group('Fixes',
      line('Reset client', 'For when League or the Riot Client freezes or will not open.',
        button('pill outline', 'Reset', () => { close(open.page); post('restart'); }))),
    group('Folders',
      ...state.folders.map(folderLine),
      line('New folder', state.folders.length ? 'Add another group.' : 'Group accounts, like mains and smurfs.',
        iconButton('plus', 'New folder', () => newFolder({ quiet: true }))))), el('div', '',
    group('Shortcuts',
      shortcut('desktop', 'Desktop', state.desktopStale ? 'It opens an old copy. Turn it off and on to fix it.' : 'Open RiftKey from your desktop.', state.desktop),
      shortcut('startMenu', 'Start menu', 'Find RiftKey by searching for it.', state.startMenu)),
    group('Locations',
      line('Riot Client', state.riotFolder ?? 'Not found yet', button('pill outline', 'Change', () => post('pickRiot'))),
      line('RiftKey folder', state.home, iconButton('folder', 'Open app folder', () => post('openHome')),
        button('pill outline', 'Move', () => post('moveHome')))),
    el('div', 'foot', button('', 'Reset RiftKey', async () => { if (await askReset()) post('reset'); }),
      el('span', '', `Version ${state.version}`))));
}

// Everything that changes what the page says. Switches are left out: they already show their own change.
const signature = () => JSON.stringify([state.folders, state.accounts.map(a => a.folder), state.desktopStale, state.riotFolder, state.home]);

export function openSettings() {
  if (open) return;
  const scroller = el('div', 'settings scroll', content());
  const page = openView('settings', 'Settings', scroller, { onClose: () => { open = null; } });
  open = { page, scroller, signature: signature() };
}

/** Cross fades Settings to its new state, keeping the scroll position. */
export function refreshSettings() {
  if (!open || open.signature === signature()) return;
  open.signature = signature();
  const old = open.scroller.querySelector('.body:not(.old)');
  const next = content();
  old.before(next);
  old.classList.add('old');
  old.inert = true;
  requestAnimationFrame(() => requestAnimationFrame(() => { old.style.opacity = 0; }));
  setTimeout(() => old.remove(), FADE_MS);
}

// ---- Welcome ----

export function showWelcome() {
  if ($('welcome')) return;
  const node = el('section', 'layer welcome');
  node.id = 'welcome';
  let desktop = true;
  const finish = add => {
    post('finishWelcome', { desktop });
    if (add) openAccountPage(null);
  };
  const steps = [
    'Add each account with its Riot username and password.',
    'Drag them into folders, and back out, whenever you like.',
    'Press Sign in and let me handle the Riot Client.'
  ];
  node.append(
    el('div', 'hero', el('h1', '', 'Every account, one click away.'),
      el('p', '', 'Save the League accounts you switch between. Press Sign in on one and I close League, open the Riot Client and sign you in.')),
    el('div', 'start scroll',
      ...steps.map((text, i) => el('p', 'step', el('i', '', `0${i + 1}`), text)),
      el('div', 'group',
        line('Private by design', 'Passwords are encrypted so only your Windows user can read them.'),
        line('Ranks on every card', 'They appear after an account is signed in once, when I learn its Riot ID.'),
        line('Desktop shortcut', 'Open RiftKey from your desktop.', toggle('Desktop shortcut', true, on => { desktop = on; }))),
      el('p', 'note', state.riotFolder ? `Riot Client found at ${state.riotFolder}` : 'Riot Client not found yet. You can set its location in Settings.'),
      el('div', 'buttons', button('pill primary', 'Add your first account', () => finish(true)), button('pill quiet', 'Skip for now', () => finish(false)))));
  $('app').after(node);
  $('app').inert = true;
  requestAnimationFrame(() => requestAnimationFrame(() => node.classList.add('on')));
}

export function hideWelcome() {
  const node = $('welcome');
  if (!node) return;
  node.removeAttribute('id');
  $('app').inert = false;
  node.classList.remove('on');
  setTimeout(() => node.remove(), FADE_MS);
}
