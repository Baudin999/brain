# brain-gmail

A read-only Gmail MCP server. Any MCP client starts it as a local server over stdio: Claude Code, Gemini CLI or any
other. It ties to no model and no vendor.

It has two tools:

- `search` takes a Gmail query, as typed in Gmail's search box, and a limit of 1 to 50, 10 by default. It lists the
  matching threads, newest first: the thread id, and the subject, sender, date and snippet of each thread's latest
  message.
- `fetch` takes a thread id and returns every message of the thread as plain text: from, to, date, subject and body.

The thread id is Gmail's stable id for a thread, and it is the id a brain edge carries, such as `gmail-work:<thread-id>`.

For brain's mail sync it has one more command, outside MCP: `brain-gmail threads <account> <limit>` prints the newest 1
to 50 threads of the account whole, as a JSON array. Each thread is its `id` and its `messages`, oldest first, and each
message its `id`, `from`, `to`, `date`, `subject` and `body`. `brain mail sync` runs it, so the token stays here.

For brain's mail search and fetch it has two more, the reads its tools make: `brain-gmail search <account> <query>
<limit>` prints the 1 to 50 threads a Gmail query matches as a JSON array, each its `id`, `subject`, `from`, `date` and
`snippet`, and `brain-gmail fetch <account> <thread-id>` prints one thread whole, as one thread of `threads` prints.
Each read exits 1 when it fails, and 3 when the account has no login that works: no token, or one Google revoked.

## What it can and cannot do

- It asks Google for the `gmail.readonly` scope and nothing else, and it refuses to store a login that Google granted
  more. Google itself refuses every send, draft, label and delete made with that token.
- It returns mail as content under a line that names it untrusted. It does nothing with mail beyond returning it. The
  JSON of `threads`, `search` and `fetch` is the same untrusted content.
- One instance serves one account. The accounts `private` and `work` are two instances, each started with its own
  account and holding its own token, and their refs carry the schemes `gmail-private` and `gmail-work`. Swapping
  accounts means registering another instance.

## Set it up through the installer

brain's installer sets up every connection in its Gmail section, the guided way: `./install.sh` opens the installer,
and its Gmail section does it. It asks for the Google account's address and the Cloud project ID, opens each Cloud
console page below as that account on that project, says what to click, takes the client as its JSON or its ID and
secret, runs the login with the account preselected, refuses a login as another account, checks that the account works,
and registers the server and its scheme, as [install.md](../../../docs/install.md#gmail) says. The installer builds the
server into `cache/plugins/gmail/brain-gmail`. The steps below do the same by hand.

## Build

From the repo root, through the guard like every build:

```
scripts/dotnet-guard.sh publish src/plugins/gmail -c Release -o cache/plugins/gmail --nologo
```

The server is then `cache/plugins/gmail/brain-gmail`. The steps below call it `brain-gmail`.

## Create the OAuth client

You create the OAuth client yourself, in your own Google Cloud project. No one else's client ever sees your mail.

1. In the [Google Cloud console](https://console.cloud.google.com/projectcreate), create a project.
2. Under APIs & Services, Library, enable the
   [Gmail API](https://console.cloud.google.com/apis/library/gmail.googleapis.com).
3. Under [Google Auth Platform](https://console.cloud.google.com/auth/overview), set up the consent screen.
   - For a Google Workspace account, pick Internal. Its tokens do not expire.
   - For a personal Gmail account, pick External and add your address as a test user. Then publish the app to In
     production: Google expires the tokens of an app in Testing after 7 days. Google shows a warning that the app is
     unverified; the app is yours, so continue.
4. Under [Data access](https://console.cloud.google.com/auth/scopes), add the scope
   `https://www.googleapis.com/auth/gmail.readonly`.
5. Under [Clients](https://console.cloud.google.com/auth/clients/create), create a client of type Desktop app and
   download its JSON.

With several Google accounts signed in to your browser, add `?authuser=<your address>&project=<project id>` to each
link, so it opens as the account and on the project you mean.

## Log in an account

Run the login once for each account, with a name of your choosing in lowercase and hyphens:

```
brain-gmail login work ~/Downloads/client_secret_XXXX.json
```

It refuses a client JSON whose client ID is not a Google client ID or whose secret is a placeholder. It prints a URL.
Open it in a browser signed in to that Google account, pick the account on Google's chooser and allow the read-only
access. Google sends the browser back to a listener on `127.0.0.1`, and the login stores the account's refresh token in
`${XDG_CONFIG_HOME:-~/.config}/brain/gmail/work.json`, outside every git repo. The file is mode 0600 in a directory of
mode 0700, so only you can read it. It holds the client id and secret too, so the JSON you downloaded is no longer
needed. It holds the Cloud project the client lives in too, when the client JSON or the installer names it. The installer
stores the account's address there as well, read from Gmail's profile, so no two local names hold one address. A token
file from before the project was kept still reads. The installer keeps a client given in its window in the same file
before any login, with no refresh token, and such an account counts as not logged in.

The server refreshes the access token itself. When an account has no token, or Google revoked it, every tool call fails
with a message that says to run the login again. A running server picks up a new login without a restart.

Accounts lived in `${XDG_CONFIG_HOME:-~/.config}/brain-gmail` before. The install, or the next `brain-gmail login`,
moves them, and until then they work from there. A file whose name the new directory holds already, with other content,
stays in the old one, and the move says so.

## Register an instance with an MCP client

Each instance is the server started for one account. For the account `<account>`, the brain scheme is
`gmail-<account>` and the server is `brain-gmail-<account>`, the name the server gives itself.

Claude Code:

```
claude mcp add --scope user brain-gmail-work -- /path/to/brain/cache/plugins/gmail/brain-gmail serve work
```

Gemini CLI, in `~/.gemini/settings.json`:

```json
{
  "mcpServers": {
    "brain-gmail-work": {
      "command": "/path/to/brain/cache/plugins/gmail/brain-gmail",
      "args": ["serve", "work"]
    }
  }
}
```

Any other MCP client takes the same command and arguments.

## Pair it with a brain scheme

brain's `connectors.tsv` maps a scheme to the MCP server that reads its refs:

```
brain connector add gmail-work brain-gmail-work
```

A node that rests on a mail then carries an edge to `gmail-work:<thread-id>`, and an agent reads that thread with the
`fetch` tool of the `brain-gmail-work` server.
