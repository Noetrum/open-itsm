# Live chat

Requesters can talk with the team that handles their ticket, on the ticket's own page. Every message is a public note on
the ticket, so the conversation stays there, for everyone who can open it. It's off until you turn it on.

## Turning it on

1. Turn on **Live chat** in **Settings**.
2. Choose the teams in **Assignment**, with the box under **Live chat**. This needs `queues.manage`.
3. People who answer chats choose **Live chat: Available** in their account menu or on the **Chats** page.

Answering needs `workitems.chat`. Agents and Team Leads have it for their own and their teams' tickets, and Service Desk Managers for all.
Custom roles don't get it by themselves, also those that were cloned from one of these: add it where it's needed.

## How it goes

- On an open incident or request, its requester sees **Chat with us** while chat is on for the ticket's team and someone who may answer that ticket
  is available. Otherwise they reply on the ticket as always. They can have one chat at a time, and never see who is available or how many.
- The chat then waits on the **Chats** page of everyone who may answer it. The first to choose **Answer** gets it. If the ticket is in one of their teams
  and has no assignee, it's assigned to them too.
- Either of them can end it. It also ends when the ticket is closed or the requester's page has been gone for 3 minutes.
- If the person answering is gone for 3 minutes, the chat waits for someone else. Another page of the app counts as still there.
- When nobody answers in time, the chat ends and the requester is told that the team will reply on the ticket.

People stay available while the app is open in their browser, and for 3 minutes after that. Someone who paused automatic assignment doesn't count
as available.

## Alerts in the browser

The browser tab's title starts with how many chats want attention, such as **(2)**: those waiting for an answer, and one's own with new messages.
A short sound plays when a new chat is waiting for someone who is available, and when a message arrives in a chat while its page is in another tab.
Requesters get both for the team's messages while they're in another tab.

Everyone can turn the sound off with **Sound on** next to their availability or in the chat. That's remembered per browser. Browsers allow sound
only after someone has clicked or typed on the page, and can slow down tabs that have been in the background for a while, so an alert there can come
up to a minute late.

## Notifications

Nobody is notified for each message. When a chat ends, the requester hears of messages they haven't seen, and so does the assignee, or else the team.
Watchers hear that there was a chat. The [Teams and Slack connector](chat-connector.md) doesn't post chat messages.

Integrations do get `workitem.note_added` for each message, with a `chatId` that ordinary notes don't have. A first message from the team counts as the
response for [service levels](service-levels.md), like any public note.

## Limits

These can be [changed in the app](installation.md#settings-changed-in-the-app).

| Setting | Default | Range |
| --- | --- | --- |
| Minutes to answer a chat | 5 | 1 to 60 |
| Chats one person can answer at a time | 3 | 1 to 10 |

A message can have 4,000 characters, and a chat 500 messages. The app asks for new messages every 2 seconds during a chat, so nothing special is needed
in a reverse proxy.
