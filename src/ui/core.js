// Shared by every part of the page: the state C# sends, messages back to it, and small drawing helpers.

export let state = { accounts: [], folders: [], filter: 'all', busy: null, welcomed: true, ranks: { busy: false, done: 0, total: 0 } };
export const setState = next => { state = next; };

export const post = (type, data = {}) => window.chrome.webview.postMessage({ type, ...data });

export const $ = id => document.getElementById(id);

/** Builds an element. Text always goes in as text, never as HTML. */
export function el(tag, className = '', ...children) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  node.append(...children.filter(child => child !== null && child !== undefined));
  return node;
}

export function button(className, content, onClick, label) {
  const node = el('button', className, content);
  node.type = 'button';
  if (label) {
    node.setAttribute('aria-label', label);
    node.dataset.tip = label;
  }
  node.addEventListener('click', onClick);
  return node;
}

function gearPath() {
  const points = [];
  for (let tooth = 0; tooth < 8; tooth++) {
    for (const [offset, radius] of [[-.36, 6], [-.2, 8], [.2, 8], [.36, 6]]) {
      const angle = tooth * Math.PI / 4 + offset;
      points.push(`${(10 + radius * Math.cos(angle)).toFixed(2)} ${(10 + radius * Math.sin(angle)).toFixed(2)}`);
    }
  }
  return `M${points.join('L')}Z`;
}

const circle = (x, y, r) => `M${x - r} ${y}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0`;
const dots = (xs, ys, r) => ys.flatMap(y => xs.map(x => circle(x, y, r))).join('');

// Each icon is [box size, path]
const ICONS = {
  user: [20, circle(10, 6.8, 3.1) + 'M4 16.4C4 13.4 6.6 11.8 10 11.8S16 13.4 16 16.4'],
  live: [20, circle(10, 10, 6.6) + circle(10, 10, 2.2)],
  plus: [20, 'M4 10H16M10 4V16'],
  search: [20, circle(9, 9, 5.5) + 'M13 13L17 17'],
  gear: [20, gearPath() + circle(10, 10, 2.6)],
  back: [20, 'M12 4.5L6.5 10L12 15.5'],
  pencil: [20, 'M4 16L4.8 12.6L13.2 4.2A1.6 1.6 0 0 1 15.5 4.2L15.8 4.5A1.6 1.6 0 0 1 15.8 6.8L7.4 15.2ZM11.8 5.6L14.4 8.2'],
  trash: [20, 'M4 5.5H16M8 5.5V3.8H12V5.5M5.5 5.5L6.3 16.2H13.7L14.5 5.5M8.6 8.5V13M11.4 8.5V13'],
  folder: [20, 'M3 15.5V4.8H8L9.8 6.8H17V15.5Z'],
  folderPlus: [20, 'M3 15.5V4.8H8L9.8 6.8H17V15.5ZM10 8.8V13.4M7.7 11.1H12.3'],
  close: [20, 'M6 6L14 14M14 6L6 14'],
  check: [20, 'M4.5 10.2L8.2 13.8L15.5 5.8'],
  arrow: [20, 'M4 10H16M11.5 5.5L16 10L11.5 14.5'],
  refresh: [20, 'M16 10A6 6 0 1 1 14.2 5.8M16.2 3.4V6.6H13'],
  power: [20, 'M10 3.2V9.6M6.3 5.5A6 6 0 1 0 13.7 5.5'],
  info: [20, circle(10, 10, 6.8) + 'M10 9.2V13.6M10 6.4V6.6'],
  chevron: [12, 'M3 4.5L6 7.5L9 4.5'],
  dots: [20, dots([10], [4.5, 10, 15.5], 1.6)],
  grip: [10, dots([2.5, 7], [1, 5.5, 10], 1.1)]
};

const SVG = 'http://www.w3.org/2000/svg';

export function icon(name) {
  const [size, path] = ICONS[name];
  const svg = document.createElementNS(SVG, 'svg');
  const height = name === 'grip' ? 14 : size;
  svg.setAttribute('viewBox', name === 'grip' ? '0 -1.5 10 14' : `0 0 ${size} ${size}`);
  svg.setAttribute('width', size);
  svg.setAttribute('height', height);
  svg.setAttribute('class', `i-${name}`);
  const shape = document.createElementNS(SVG, 'path');
  shape.setAttribute('d', path);
  svg.append(shape);
  return svg;
}

// ---- Accounts ----

export const nameOf = account => account.label || account.riotId || account.username;
export const findAccount = id => state.accounts.find(account => account.id === id);
export const findFolder = id => state.folders.find(folder => folder.id === id);
export const folderOf = account => findFolder(account.folder)?.id ?? '';
export const accountsIn = folder => state.accounts.filter(account => folderOf(account) === folder);

export function lastUsed(iso) {
  if (!iso) return 'Not used yet';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  const midnight = day => new Date(day.getFullYear(), day.getMonth(), day.getDate());
  const days = Math.round((midnight(new Date()) - midnight(date)) / 86400000);
  if (days <= 0) return 'Used today';
  if (days === 1) return 'Used yesterday';
  if (days < 30) return `Used ${days} days ago`;
  return `Used ${date.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })}`;
}

/** How long ago, in words. */
export function ago(iso) {
  const minutes = Math.floor((Date.now() - new Date(iso).getTime()) / 60000);
  if (Number.isNaN(minutes)) return '';
  if (minutes < 1) return 'just now';
  if (minutes < 60) return `${minutes} min ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return hours === 1 ? '1 hour ago' : `${hours} hours ago`;
  const days = Math.floor(hours / 24);
  return days === 1 ? 'yesterday' : `${days} days ago`;
}

export const SERVERS = [
  ['NA', 'North America'], ['EUW', 'Europe West'], ['EUNE', 'Europe Nordic and East'], ['KR', 'Korea'], ['BR', 'Brazil'],
  ['LAN', 'Latin America North'], ['LAS', 'Latin America South'], ['OCE', 'Oceania'], ['TR', 'Turkey'], ['RU', 'Russia'],
  ['JP', 'Japan'], ['ME', 'Middle East'], ['SEA', 'Southeast Asia'], ['TW', 'Taiwan, Hong Kong and Macao'], ['VN', 'Vietnam']
];

// ---- Status line ----

const STATUS_MS = 6000;
let statusTimer = 0;

export function setStatus(text) {
  const line = $('status');
  const bad = /^(Something went wrong|Could not)/.test(text);
  clearTimeout(statusTimer);
  line.classList.toggle('on', Boolean(text));
  if (!text) return;
  line.lastElementChild.textContent = text;
  line.classList.toggle('bad', bad);
  line.classList.toggle('good', text.startsWith('Signed in'));
  if (!bad) statusTimer = setTimeout(() => setStatus(''), STATUS_MS);
}
