# brain-slack

A read-only Slack MCP server. Any MCP client starts it as a local server over stdio: Claude Code, Gemini CLI or any
other. It ties to no model and no vendor.

It has two tools:

- `search` takes words, with Slack's own search filters when wanted, and a limit of 1 to 20, 10 by default. It lists the
  matching messages, best first: the thread id, date, channel, sender and text of each.
- `fetch` takes a thread id, or a link to a message as Slack copies it, and returns every message of the thread as plain
  text, with people's names in place of their ids: from, date and text.

The thread id is `<channel-id>/<thread-ts>`, Slack's own stable ids, and it is the id a brain edge carries, such as
`slack-mstr:<channel-id>/<thread-ts>`.

For [`brain slack`](../../../docs/cli.md#brain-slack) it has the same two reads as commands: `brain-slack search
<workspace> <query> <limit>` prints a JSON array of messages, each its `thread`, `date`, `channel`, `from` and `text`,
and `brain-slack fetch <workspace> <thread>` prints one thread, its `id` and its `messages`, oldest first, each its
`date`, `from` and `text`. Each read exits 1 when it fails, and 3 when the workspace has no login that works: no token,
or one Slack refused.

## What it can and cannot do

- It reads everything the user can see: public and private channels, group DMs and DMs. It is live: it stores no
  message.
- It makes four calls to Slack and no other: `auth.test`, `assistant.search.context`, `conversations.replies` and
  `users.info`. Each only reads. The app's scopes below allow no write either, so Slack itself refuses one.
- It returns messages as content under a line that names them untrusted. It does nothing with them beyond returning
  them. The JSON of `search` and `fetch` is the same untrusted content.
- It names a message's files and reads none.
- One instance serves one workspace. Two workspaces are two instances, each with its own token and scheme.
- Slack allows a user about 10 searches a minute, and 5 pages of a thread a minute with 100 messages each. Past that a
  call fails and says how long to wait. A thread of more than about 500 messages meets the limit on a later page: the
  fetch then says it is too long and how many messages Slack gave, and shows none. Every try starts at the first
  message, so waiting does not make such a thread readable.
- Slack enables `assistant.search.context` per workspace. Where it has not, a search fails with `feature_not_enabled`
  and says so; `fetch` still works. When Slack only has trouble with its search, the failure says to try again.

## Build

`./install.sh` builds it with brain, into `cache/plugins/slack/brain-slack`. By hand, from the repo root, through the
guard like every build:

```
scripts/dotnet-guard.sh publish src/plugins/slack -c Release -o cache/plugins/slack --nologo
```

The steps below call it `brain-slack`.

## Create the Slack app

You create the app yourself, in your own workspace. A workspace may ask an admin to approve it.

1. At [api.slack.com/apps](https://api.slack.com/apps), create an app in the workspace.
2. Under OAuth & Permissions, add these User Token Scopes and no others: `search:read.public`, `search:read.private`,
   `search:read.im`, `search:read.mpim`, `channels:history`, `groups:history`, `im:history`, `mpim:history` and
   `users:read`.
3. Install the app to the workspace, and copy the User OAuth Token, which starts with `xoxp-`.

## Log in a workspace

Run the login once for each workspace, with a name of your choosing in lowercase and hyphens. It reads the token from
stdin: at a terminal it asks for it and does not show it, and it takes one line of a pipe or a file as well.

```
brain-slack login mstr
```

It takes no token as an argument, where the shell's history would keep it, and refuses one given as the name. It refuses
any token but a user token, checks the token with Slack's `auth.test`, and stores it in
`${XDG_CONFIG_HOME:-~/.config}/brain/slack/mstr.json`, outside every git repo. The file is mode 0600 in a directory of
mode 0700, so only you can read it. No output, error or log shows the token.

When a workspace has no token, or Slack refused it, every tool call fails with a message that says to run the login
again. A running server picks up a new login without a restart. To log out, delete the file.

Then register the scheme brain reads it by, `slack-<workspace>`, for the server `brain-slack-<workspace>`:

```
brain connector add slack-mstr brain-slack-mstr
```

`brain slack search slack-mstr <words>` now works. A node that rests on a thread carries an edge to
`slack-mstr:<channel-id>/<thread-ts>`.

## Register it with an MCP client

`brain slack` needs no MCP client. For the tools in Claude Code:

```
claude mcp add --scope user brain-slack-mstr -- /path/to/brain/cache/plugins/slack/brain-slack serve mstr
```

Any other MCP client takes the same command and arguments.
