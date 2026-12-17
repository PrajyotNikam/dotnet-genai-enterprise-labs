'use strict';

const connection = new signalR.HubConnectionBuilder()
  .withUrl('/hubs/support')
  .withAutomaticReconnect()
  .build();

const el = (id) => document.getElementById(id);
let conversationId = sessionStorage.getItem('conversationId');

function render(message) {
  if (document.getElementById(`m-${message.id}`)) return;
  const row = document.createElement('div');
  row.id = `m-${message.id}`;
  row.className = `bubble ${message.sender.toLowerCase()}`;
  const who = document.createElement('span');
  who.className = 'who';
  who.textContent = message.sender === 'Customer' ? 'You' : message.senderName;
  const body = document.createElement('p');
  body.textContent = message.text;
  row.append(who, body);
  el('messages').append(row);
  el('messages').scrollTop = el('messages').scrollHeight;
}

function showChat(details) {
  conversationId = details.conversation.id;
  sessionStorage.setItem('conversationId', conversationId);
  el('start').hidden = true;
  el('chat').hidden = false;
  details.messages.forEach(render);
  updateStatus(details.conversation.status, details.conversation.assignedAgent);
}

function updateStatus(status, agent) {
  el('status').textContent =
    status === 'Escalated'
      ? agent ? `You're chatting with ${agent}` : 'Connecting you to a support specialist…'
      : status === 'Resolved' ? 'Conversation resolved. Send a message to reopen it.'
      : 'Connected to Ava (virtual assistant)';
}

connection.on('messageAdded', (message) => {
  if (message.conversationId !== conversationId) return;
  render(message);
  if (message.sender !== 'Customer') el('typing').hidden = true;
  if (message.sender === 'Agent') updateStatus('Escalated', message.senderName);
});

el('start').addEventListener('submit', async (event) => {
  event.preventDefault();
  try {
    showChat(await connection.invoke('StartConversation', el('name').value, el('email').value));
  } catch (err) {
    alert(err.message);
  }
});

el('composer').addEventListener('submit', async (event) => {
  event.preventDefault();
  const text = el('text').value.trim();
  if (!text) return;
  el('text').value = '';
  el('typing').hidden = false;
  try {
    await connection.invoke('SendCustomerMessage', conversationId, text);
  } catch (err) {
    el('typing').hidden = true;
    alert(err.message);
  }
});

(async () => {
  await connection.start();
  if (conversationId) {
    try {
      showChat(await connection.invoke('JoinConversation', conversationId));
    } catch {
      sessionStorage.removeItem('conversationId');
      conversationId = null;
    }
  }
})();
