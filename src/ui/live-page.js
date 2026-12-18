// The Live page: picks during champion select, then everyone in the running game.
import { $, post, el, button, icon } from './core.js';
import { openView, openMenu } from './layers.js';

const ROLE_NAMES = { top: 'Top', jungle: 'Jungle', mid: 'Mid', adc: 'Bot', support: 'Support' };
const GOOD = 52, BAD = 48;

let live = { phase: 'closed', state: 'none' };
let open = null;

// ---- The bar on the main screen ----

const BAR = {
  closed: ['Live game', 'League is not open'],
  idle: ['Live game', 'Not in a game right now'],
  draft: ['Champion select', 'See who to pick'],
  game: ['Live game', 'See both teams']
};

function renderBar() {
  const [title, detail] = BAR[live.phase];
  $('liveBar').classList.toggle('now', live.phase === 'draft' || live.phase === 'game');
  $('liveTitle').textContent = title;
  $('liveDetail').textContent = detail;
}

export function startLive() {
  $('liveBar').prepend(icon('live'));
  $('liveBar').addEventListener('click', openLive);
  renderBar();
}

// ---- Small pieces ----

const games = count => `${count.toLocaleString('en-US')} ${count === 1 ? 'game' : 'games'}`;
const percent = value => `${value % 1 ? value.toFixed(1) : value}%`;

/** Riot's own champion pictures. They only ever come from Riot's public image server. */
function portrait(face, className = '') {
  if (!face) return el('i', `face blank ${className}`);
  const image = Object.assign(el('img', `face ${className}`), { alt: face.name, draggable: false, referrerPolicy: 'no-referrer', decoding: 'sync' });
  image.addEventListener('error', () => image.replaceWith(el('i', `face blank ${className}`)), { once: true });
  image.src = face.icon;
  return image;
}

function rate(record) {
  const node = el('b', 'rate', percent(record.percent));
  if (record.percent >= GOOD) node.classList.add('good');
  if (record.percent <= BAD) node.classList.add('bad');
  return node;
}

const message = (title, text) => el('div', 'live-empty', el('h2', '', title), text ? el('p', '', text) : null);

// ---- Champion select ----

function rolePicker() {
  const node = button('box select role', el('span', '', ROLE_NAMES[live.role] ?? 'Choose your role'), () => {
    const items = Object.entries(ROLE_NAMES).map(([role, text]) => ({ text, checked: role === live.role, run: () => post('liveRole', { role }) }));
    openMenu(items, node.getBoundingClientRect(), { width: 232 });
  });
  node.append(icon('chevron'));
  node.setAttribute('aria-label', 'Your role');
  return node;
}

function enemyButton({ face, role }) {
  const isOpponent = live.opponent?.id === face.id;
  const node = button(`enemy ${isOpponent ? 'on' : ''}`, portrait(face), () => post('liveOpponent', { champion: face.id }));
  node.append(el('small', '', ROLE_NAMES[role] ?? ''));
  node.setAttribute('aria-label', `${face.name}, set as your lane opponent`);
  node.setAttribute('aria-pressed', isOpponent);
  node.title = face.name;
  return node;
}

const MODES = { counter: 'Counter pick', blind: 'Blind pick' };

/** Counter picks answer the lane opponent. Blind picks are for choosing before the opponent shows. */
function modePicker() {
  const node = el('div', 'modes');
  node.setAttribute('role', 'group');
  node.setAttribute('aria-label', 'Kind of pick');
  for (const [mode, text] of Object.entries(MODES)) {
    const choice = button(`mode ${live.mode === mode ? 'on' : ''}`, text, () => post('liveMode', { mode }));
    choice.setAttribute('aria-label', text);
    choice.setAttribute('aria-pressed', live.mode === mode);
    node.append(choice);
  }
  return node;
}

function draftTop(isLocked = false) {
  const enemies = el('div', 'enemies', ...live.enemies.map(enemyButton));
  if (!live.enemies.length) enemies.append(el('span', 'quiet', 'No enemy picks yet'));
  return el('div', 'draft-top',
    el('div', '', el('div', 'group-label', 'Your role'), rolePicker()),
    isLocked ? null : el('div', '', el('div', 'group-label', 'Kind of pick'), modePicker()),
    el('div', 'grow', el('div', 'group-label', 'Enemy team'), enemies));
}

const VERDICTS = { favored: 'Favored', even: 'Even', hard: 'Hard' };
const verdict = word => (word ? el('span', `verdict ${word}`, VERDICTS[word]) : null);

/** Winning the lane and winning the game are different things, so say so when they disagree. */
function laneText({ early, verdict: word }) {
  if (early === 'ahead') return word === 'hard' ? 'Wins lane, but falls off later' : 'Wins lane';
  if (early === 'behind') return word === 'favored' ? 'Loses lane, but wins later' : 'Loses lane';
  return early === 'even' ? 'Even lane' : null;
}

function pickRow(pick) {
  const isBlind = live.mode === 'blind';
  const shown = pick.lane ?? pick.overall;
  const reasons = [
    pick.mine ? `You win ${percent(pick.mine.percent)} in ${games(pick.mine.games)}` : null,
    ...pick.reasons,
    pick.tier <= 2 ? 'Strong in this role right now' : null
  ].filter(Boolean).slice(0, 2);
  const side = pick.lane ? `vs ${live.opponent.name}, ${games(pick.lane.games)}` : 'in this role overall';
  return el('div', 'pick', portrait(pick.face, 'big'),
    el('b', 'pick-name', pick.face.name, verdict(pick.verdict)),
    el('div', 'lane', isBlind ? hardestText(pick) : laneText(pick) ?? ''),
    el('div', 'why', ...reasons.map(text => el('small', '', text))),
    el('div', 'numbers', rate(shown), el('small', '', side)));
}

/** The one common lane a blind pick would least like to meet. */
const hardestText = ({ hardest }) => (hardest ? `${hardest.name}, ${percent(hardest.percent)}` : 'No bad lane stands out');

const pickHead = middle => el('div', 'pick-head', ...['Champion', middle, 'Why', 'Win rate'].map(text => el('span', '', text)));

// ---- Runes, spells, build and skill order, drawn the way League shows them ----

/** Riot's own pictures again. The name is always next to it or in its label, so a missing picture loses nothing. */
function pic(item, className = '') {
  if (!item.icon) return el('i', `pic blank ${className}`);
  const image = Object.assign(el('img', `pic ${className}`), { alt: '', title: item.name, draggable: false, referrerPolicy: 'no-referrer' });
  image.addEventListener('error', () => image.replaceWith(el('i', `pic blank ${className}`)), { once: true });
  image.src = item.icon;
  return image;
}

const rune = (item, className = '') => el('div', `rune ${className}`, pic(item), el('span', '', item.name));

function runesBox({ primary, secondary, shards }) {
  const tree = (name, picture, rows) => el('div', 'tree', el('div', 'tree-name', picture, el('b', '', name)), ...rows);
  return el('div', 'group runes',
    tree(primary.tree.name, pic(primary.tree, 'small'), [rune(primary.keystone, 'keystone'), ...primary.runes.map(item => rune(item))]),
    el('div', 'tree-side',
      secondary ? tree(secondary.tree.name, pic(secondary.tree, 'small'), secondary.runes.map(item => rune(item))) : null,
      shards.length ? tree('Shards', null, shards.map(item => rune(item, 'shard'))) : null));
}

const then = () => el('span', 'then', icon('chevron'));

/** A row of pictures with their names under them. With isOrdered, an arrow between each says which comes first. */
function strip(list, isOrdered = false) {
  const cells = list.map(item => el('div', 'item', pic(item),
    item.key ? el('em', 'key', item.key) : item.count > 1 ? el('em', '', `${item.count}`) : null, el('small', '', item.name)));
  return el('div', 'strip', ...(isOrdered ? cells.flatMap((cell, at) => (at ? [then(), cell] : [cell])) : cells));
}

const fact = (name, content) => el('div', 'fact', el('span', '', name), content);

function setupRows(setup, state) {
  if (!setup) {
    return state === 'waiting' ? [el('div', 'group-label', 'Runes and build'), el('p', 'tip-text boxed', 'Looking up what most players bring.')] : [];
  }
  const facts = [
    setup.spells.length ? fact('Summoner spells', strip(setup.spells)) : null,
    setup.start.length ? fact('Start with', strip(setup.start)) : null,
    setup.core.length ? fact('Core items, in order', strip(setup.core, true)) : null,
    setup.boots ? fact('Boots', strip([setup.boots])) : null,
    setup.skills.length ? fact('Skill order, max first to last', strip(setup.skills, true)) : null
  ].filter(Boolean);
  return [
    ...(setup.runes ? [el('div', 'group-label', 'Runes'), runesBox(setup.runes)] : []),
    ...(facts.length ? [el('div', 'group-label', 'Spells, build and skills'), el('div', 'group facts', ...facts)] : []),
    el('p', 'live-source', `What most players bring. From ${setup.source}.`)
  ];
}

const DUEL = { ahead: 'You win most one on one fights', behind: 'They win most one on one fights', even: 'One on one fights are even' };

function matchup(title, info) {
  const { face, against, tip, setup, setupState } = info;
  const { opponent } = live;
  const lines = opponent ? [laneText(info), DUEL[info.duel]].filter(Boolean) : ['Your lane opponent has not shown yet'];
  const side = opponent ? `vs ${opponent.name}, ${against ? games(against.games) : ''}` : '';
  return el('div', 'pair', el('div', '', el('div', 'group-label', title),
    el('div', 'group', el('div', 'pick mine', portrait(face, 'big'),
      el('div', 'grow', el('b', 'pick-name', face.name, verdict(info.verdict)), ...lines.map(text => el('small', '', text))),
      against ? el('div', 'numbers', rate(against), el('small', '', side)) : null)),
    ...(tip ? [el('div', 'group-label', `Tip against ${opponent.name}`), el('p', 'tip-text boxed', tip)] : [])),
    el('div', '', ...setupRows(setup, setupState)));
}

function draftContent() {
  const { role, opponent, lane, picks, locked } = live;
  if (locked) return [draftTop(true), matchup('You locked in', locked)];
  if (!role) return [draftTop(), message('Which role are you playing?', 'League did not say. Choose it above to see picks.')];
  const isBlind = live.mode === 'blind';
  if (live.isChoosing) {
    return [draftTop(), message('Comparing champions', opponent && !isBlind ? `Checking who does well against ${opponent.name}.` : 'Checking who holds up in this role.')];
  }
  if (!picks.length) return [draftTop(), message('No picks to suggest', 'Nothing you own in this role is free right now.')];
  const mine = live.hasPool ? ' Champions you play rank higher.' : '';
  if (isBlind) {
    const note = `Blind picks have few bad lanes and fit both teams so far, for when you pick before your lane opponent.${mine}`;
    return [draftTop(), el('div', 'group-label', `Safe blind picks for ${ROLE_NAMES[role]}`),
      el('div', 'group', pickHead('Hardest common lane'), ...picks.map(pickRow)), el('p', 'live-note', note)];
  }
  const isMatchup = picks.some(pick => pick.lane);
  const heading = isMatchup ? `Good into ${opponent.name}` : `Strong ${ROLE_NAMES[role]} picks`;
  const note = lane === 'failed' ? 'Could not load this matchup, so these are the strongest picks overall.'
    : opponent && !isMatchup ? `${opponent.name} is rare in this role, so these are the strongest picks overall.`
    : opponent ? 'Wrong opponent? Click the right one above.'
      : 'These change as soon as your lane opponent shows their pick.';
  return [draftTop(), el('div', 'group-label', heading),
    el('div', 'group', pickHead(isMatchup ? 'Lane phase' : ''), ...picks.map(pickRow)), el('p', 'live-note', note + mine)];
}

// ---- The running game ----

const TIER_NAMES = tier => tier.charAt(0) + tier.slice(1).toLowerCase();
const NO_DIVISION = ['MASTER', 'GRANDMASTER', 'CHALLENGER'];

function rankText({ tier, division, points }) {
  if (!tier) return 'Unranked';
  return NO_DIVISION.includes(tier) ? `${TIER_NAMES(tier)} ${points} LP` : `${TIER_NAMES(tier)} ${division}, ${points} LP`;
}

const cell = (title, detail) => el('div', 'cell', title, el('small', '', detail));

function playerCells(player) {
  if (player.state === 'waiting') return [cell('', 'Looking up'), cell('', '')];
  if (player.isBot) return [cell('', ''), cell(el('b', '', 'Bot'), '')];
  if (player.state === 'failed') return [cell('', ''), cell('', 'No answer yet')];
  if (!player.rank) return [cell('', ''), cell('', player.name ? 'Not on OP.GG' : '')];
  const { rank, record } = player;
  return [
    record ? cell(rate(record), `${games(record.games)}${player.kda ? `, ${player.kda} KDA` : ''}`) : cell('', 'Not a usual pick'),
    cell(el('b', '', rankText(rank)), rank.record.games ? `${percent(rank.record.percent)} of ${games(rank.record.games)}` : 'No ranked games')
  ];
}

function playerRow(player) {
  const name = player.isBot ? player.champion : player.name ?? 'Hidden name';
  const who = el('div', 'who', el('b', '', player.champion), el('small', '', player.isMe ? 'You' : name));
  who.title = player.tag ? `${name}#${player.tag}` : name;
  const state = `${player.isMe ? 'me' : ''} ${player.isOpponent ? 'opponent' : ''}`;
  return el('div', `player ${state}`, portrait(player.face), who, el('div', 'score', player.score), ...playerCells(player));
}

function gameContent() {
  const { teams, lane, opponent } = live;
  const head = name => el('div', 'player-head', el('span', '', name), el('span', '', 'Score'), el('span', '', 'On champion'), el('span', '', 'Solo queue'));
  const both = el('div', 'teams', ...teams.map(team => el('div', '', head(team.name), el('div', 'group team', ...team.players.map(playerRow)))));
  return lane && opponent ? [both, matchup('Your lane', lane)] : [both];
}

// ---- The page ----

const listed = names => (names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names.at(-1)}` : names[0] ?? '');

/** Which ranks the numbers are for and which sites they come from. Says so when a site only gave what was saved earlier. */
function sourceLine() {
  const { stats } = live;
  if (!stats?.sources.length) return '';
  const late = stats.stale.length ? ` ${listed(stats.stale)} did not answer just now, so ${stats.stale.length > 1 ? 'their' : 'its'} numbers are the last ones saved.` : '';
  return el('p', 'live-source', `${stats.rank ? `Stats for ${stats.rank}, from` : 'Stats from'} ${listed(stats.sources)}.${late}`);
}

function content() {
  const { phase, state, note } = live;
  if (phase === 'closed') return [message('League is not open', 'Start League and this page fills in by itself, from champion select to the end of the game.')];
  if (phase === 'idle') return [message('Not in a game right now', 'Leave this open. Picks show up in champion select, and every player shows up once the game starts.')];
  if (state === 'waiting') return [message(phase === 'draft' ? 'Getting champion select' : 'Getting your game', note)];
  if (state !== 'ready') return [message(state === 'failed' ? 'No answer yet' : 'Nothing to show', note)];
  return phase === 'draft' ? draftContent() : gameContent();
}

function renderPage() {
  const focused = open.body.contains(document.activeElement) ? document.activeElement.getAttribute('aria-label') : null;
  const stage = `${live.phase} ${live.state} ${Boolean(live.locked)}`;
  if (stage !== open.stage) open.body.scrollTop = 0;
  open.stage = stage;
  open.body.replaceChildren(...content(), live.state === 'ready' ? sourceLine() : '');
  open.page.node.querySelector('h1').textContent = live.phase === 'draft' ? 'Champion select' : 'Live game';
  // Everything was drawn again, so hand the keyboard back to the same button
  if (focused) [...open.body.querySelectorAll('button')].find(b => b.getAttribute('aria-label') === focused)?.focus({ preventScroll: true });
}

export function openLive() {
  if (open) return;
  const body = el('div', 'live scroll');
  const page = openView('live', 'Live game', body, { onClose: () => { open = null; post('liveOpen', { on: false }); } });
  open = { page, body };
  // Only the headline is known until the page asks for the rest
  live = { phase: live.phase, state: live.phase === 'draft' || live.phase === 'game' ? 'waiting' : 'none' };
  renderPage();
  post('liveOpen', { on: true });
}

/** C# sends this whenever something changed. */
export function receiveLive(message) {
  live = message;
  renderBar();
  if (open) renderPage();
}
