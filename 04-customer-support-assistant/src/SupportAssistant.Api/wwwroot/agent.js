'use strict';

const connection = new signalR.HubConnectionBuilder()
  .withUrl('/hubs/support')
  .withAutomaticReconnect()
  .build();

const el = (id) => document.getElementById(id);
const conversations = new Map();
let selectedId = null;
let filter = '';

function h(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = text;
  return node;
}

function sentimentBadge(sentiment, score) {
  if (!sentiment) return h('span', 'badge', 'n/a');
  const label = score === null || score === undefined ? sentiment : `${sentiment} ${score.toFixed(2)}`;
  return h('span', `badge sentiment-${sentiment.toLowerCase()}`, label);
}

function renderList() {
  const list = el('conversations');
  list.replaceChildren();
  const items = [...conversations.values()]
    .filter((c) => !filter || c.status === filter)
    .sort((a, b) => {
      const rank = (c) => (c.status === 'Escalated' ? 0 : c.status === 'Active' ? 1 : 2);
      return rank(a) - rank(b) || new Date(b.updatedAt) - new Date(a.updatedAt);
    });

  for (const c of items) {
    const li = h('li', `${c.status.toLowerCase()}${c.id === selectedId ? ' selected' : ''}`);
    const top = h('div', 'row');
    top.append(h('strong', null, c.customerName), h('span', `status ${c.status.toLowerCase()}`, c.priority ? `${c.status} · ${c.priority}` : c.status));
    const bottom = h('div', 'row');
    bottom.append(h('span', 'muted', c.category ?? 'New'), sentimentBadge(c.latestSentiment, c.latestSentimentScore));
    li.append(top, bottom);
    li.addEventListener('click', () => select(c.id));
    list.append(li);
  }
}

async function refreshStats() {
  const stats = await fetch('/api/analytics').then((r) => r.json());
  el('stats').replaceChildren(
    ...[
      ['Total', stats.totalConversations],
      ['Escalated', stats.escalated],
      ['Bot', stats.active],
      ['Avg sentiment', stats.averageSentiment ?? '–'],
    ].map(([label, value]) => {
      const box = h('div', 'stat');
      box.append(h('span', 'value', String(value)), h('span', 'label', label));
      return box;
    }),
  );
}

async function select(id) {
  selectedId = id;
  renderList();
  const details = await fetch(`/api/conversations/${id}`).then((r) => r.json());
  conversations.set(id, details.conversation);
  renderDetail(details.conversation, details.messages);
}

function renderDetail(c, messages) {
  const detail = el('detail');
  detail.replaceChildren();

  const header = h('div', 'detail-header');
  header.append(h('h2', null, `${c.customerName} <${c.customerEmail}>`));
  const meta = h('div', 'meta');
  meta.append(h('span', `status ${c.status.toLowerCase()}`, c.status), h('span', 'badge', c.category ?? 'Uncategorised'), sentimentBadge(c.latestSentiment, c.latestSentimentScore));
  header.append(meta);
  if (c.escalationReason) header.append(h('p', 'reason', `Escalated (${c.priority}): ${c.escalationReason}`));
  if (c.summary) header.append(h('p', 'summary', `AI summary: ${c.summary}`));

  const transcript = h('div', 'messages');
  transcript.id = 'transcript';
  for (const m of messages) transcript.append(messageRow(m));

  const suggestions = h('div', 'suggestions');
  if (c.suggestedReplies?.length) {
    suggestions.append(h('span', 'muted', 'Suggested replies (click to use):'));
    for (const reply of c.suggestedReplies) {
      const chip = h('button', 'chip', reply);
      chip.addEventListener('click', () => (el('reply').value = reply));
      suggestions.append(chip);
    }
  }

  const composer = h('form', 'composer');
  const input = h('input');
  input.id = 'reply';
  input.placeholder = 'Reply as agent (takes over from the bot)…';
  input.maxLength = 2000;
  const send = h('button', null, 'Send');
  const resolve = h('button', 'secondary', 'Mark resolved');
  resolve.type = 'button';
  resolve.addEventListener('click', () => connection.invoke('ResolveConversation', c.id, el('agentName').value));
  composer.append(input, send, resolve);
  composer.addEventListener('submit', async (event) => {
    event.preventDefault();
    if (!input.value.trim()) return;
    await connection.invoke('SendAgentMessage', c.id, el('agentName').value, input.value.trim());
    input.value = '';
  });

  detail.append(header, transcript, suggestions, composer);
  transcript.scrollTop = transcript.scrollHeight;
}

function messageRow(m) {
  const row = h('div', `bubble ${m.sender.toLowerCase()}`);
  const who = h('span', 'who', m.senderName);
  if (m.sentiment) who.append(' ', sentimentBadge(m.sentiment, m.sentimentScore));
  row.append(who, h('p', null, m.text));
  return row;
}

connection.on('conversationUpdated', (summary) => {
  conversations.set(summary.id, summary);
  renderList();
  refreshStats();
  if (summary.id === selectedId) select(summary.id);
});

connection.on('conversationEscalated', (summary) => {
  conversations.set(summary.id, summary);
  renderList();
  document.title = `(!) Escalation · ${summary.customerName}`;
  setTimeout(() => (document.title = 'Support agent dashboard'), 5000);
});

connection.on('messageAdded', (message) => {
  if (message.conversationId !== selectedId) return;
  const transcript = document.getElementById('transcript');
  if (transcript) {
    transcript.append(messageRow(message));
    transcript.scrollTop = transcript.scrollHeight;
  }
});

document.querySelectorAll('.filters button').forEach((button) =>
  button.addEventListener('click', () => {
    document.querySelectorAll('.filters button').forEach((b) => b.classList.remove('active'));
    button.classList.add('active');
    filter = button.dataset.filter;
    renderList();
  }),
);

(async () => {
  await connection.start();
  await connection.invoke('JoinAgentDashboard');
  const list = await fetch('/api/conversations').then((r) => r.json());
  list.forEach((c) => conversations.set(c.id, c));
  renderList();
  refreshStats();
})();
