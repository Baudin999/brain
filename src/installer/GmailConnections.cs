using System.Text.RegularExpressions;
using Brain.Gmail;
using Brain.PluginKit;

namespace BrainInstaller;

/// <summary>One stage of a connection, as the window lists it: done, failed, next or still to come.</summary>
internal sealed record StageView(string Id, string Title, string State);

/// <summary>
/// One Gmail connection as the window shows it: its local name, the scheme and server that name becomes, the Google
/// account and Cloud project it is for, its address once read, its health, what the user does now and the page that
/// does it, whether the installer works on it now and whether that is a login he can cancel, its client, whether it is
/// registered, whether removing it asks the user first, where it stands in each stage, the console steps that create its client and the errors Google may show
/// its login.
/// </summary>
internal sealed record ConnectionView(
    string Name,
    string Scheme,
    string Server,
    string? Email,
    string? Project,
    string? Address,
    string Health,
    string Detail,
    string Step,
    string? FixPage,
    bool Busy,
    bool Waiting,
    string? ClientId,
    bool Registered,
    bool AsksFirst,
    IReadOnlyList<StageView> Stages,
    string ProjectPage,
    IReadOnlyList<ConsoleStep> Console,
    IReadOnlyList<GoogleTrouble> Troubles);

/// <summary>
/// The Gmail section: every connection, where their tokens are kept, and what the directory that held them before still
/// holds.
/// </summary>
internal sealed record GmailView(IReadOnlyList<ConnectionView> Connections, string Store, FormerAccounts Former);

/// <summary>What failed for a connection, in words the user can act on, and the page that fixes it.</summary>
internal sealed record ConnectionProblem(string Text, Uri? Fix = null);

/// <summary>
/// The guided Gmail setup. A connection has a local name, lowercase and hyphens, such as <c>work</c>, which becomes the
/// scheme <c>gmail-&lt;name&gt;</c> and the server <c>brain-gmail-&lt;name&gt;</c>, and it is for one Google account,
/// by its address, with its OAuth client in one Cloud project, by its ID. Every console page it opens carries both, so
/// the browser opens it as that account on that project. With no OAuth client yet, the window walks the user through
/// creating his own and takes it as the JSON he downloaded or as its ID and secret pasted; with no token it runs the
/// login, which preselects the account on Google's chooser, and refuses a login as another account before anything is
/// stored; then it checks the connection with one call to Gmail. Each refusal, Google's on the redirect included, is
/// told with the page that fixes it, and a login that never comes back can be cancelled. Only a working connection is
/// registered, and whether it is comes from Claude Code and brain. The client is kept the moment it is given and the
/// token the moment a login gets it, in brain-gmail's own directory, mode 0600, never in install.json. A connection
/// can be removed, client and token with it.
/// </summary>
internal sealed partial class GmailConnections(AccountStore store, HttpClient http, TimeProvider time, IMachine machine, Action changed)
{
    public const string Working = "working";
    private const string Waiting = "waiting for Google in your browser";
    private const string BeingRemoved = "being removed";
    private static readonly TimeSpan LoginWait = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly Dictionary<string, State> states = new(StringComparer.Ordinal);

    /// <summary>The account <paramref name="name"/> names, refused unless it is lowercase-hyphenated.</summary>
    public static Account Named(string name)
    {
        try
        {
            return Account.Parse(name);
        }
        catch (PluginException refused)
        {
            throw new InstallerException(refused.Message, refused);
        }
    }

    public static string SchemeOf(string name) => "gmail-" + name;

    public static string ServerOf(string name) => Named(name).Server;

    /// <summary>The Google account's address as typed, or null when none is; one that is not an address is refused.</summary>
    public static string? EmailOf(string? typed)
    {
        var email = typed?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            return null;
        }

        if (!Address().IsMatch(email))
        {
            throw new InstallerException($"{email} is not an email address; give the address of the Google account, such as you@example.com");
        }

        return email;
    }

    /// <summary>The Cloud project ID as typed, or null when none is; one Google would not give a project is refused.</summary>
    public static string? ProjectOf(string? typed)
    {
        var project = typed?.Trim();
        if (string.IsNullOrEmpty(project))
        {
            return null;
        }

        if (!ProjectId().IsMatch(project))
        {
            throw new InstallerException($"{project} is not a Cloud project ID: give the ID, not the name, as the console's project picker shows it, such as example-project-123456");
        }

        return project;
    }

    /// <summary>The connections: those with a token in the store, and those the choices or this run named.</summary>
    public IReadOnlyList<string> Names()
    {
        lock (gate)
        {
            return [.. store.Names().Union(states.Keys).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Adds a connection named <paramref name="name"/> for the Google account <paramref name="email"/>, with its client in
    /// the Cloud project <paramref name="project"/>, which may follow later; a name taken is refused.
    /// </summary>
    public void Add(string name, string email, string project)
    {
        var account = Named(name);
        var address = EmailOf(email) ?? throw new InstallerException("give the address of the Google account the connection reads");
        var id = ProjectOf(project);
        lock (gate)
        {
            if (states.ContainsKey(account.Name) || store.Names().Contains(account.Name))
            {
                throw new InstallerException($"a connection named {account.Name} is there already");
            }

            states[account.Name] = new State { Email = address, Project = id };
        }

        changed();
    }

    /// <summary>
    /// Says which Google account and Cloud project the connection <paramref name="name"/> is for. Moving it to another
    /// project drops the client given for the old one and the token logged in with it, so the connection takes the new
    /// project's client and logs in again; a token of another address goes at the next check, and its client stays.
    /// Returns the path of each file it deleted.
    /// </summary>
    public IReadOnlyList<string> ChangeAccount(string name, string email, string project)
    {
        var account = Named(name);
        var address = EmailOf(email) ?? throw new InstallerException("give the address of the Google account the connection reads");
        var id = ProjectOf(project);
        IReadOnlyList<string> deleted = [];
        lock (gate)
        {
            var state = StateOf(account);
            Busy(account, state);
            var moved = state.Project is not null && state.Project != id;
            state.Email = address;
            state.Project = id;
            if (moved)
            {
                deleted = store.Remove(account);
            }

            state.Check = null;
            state.Problem = null;
        }

        changed();
        return deleted;
    }

    /// <summary>
    /// Knows the connections <paramref name="connections"/>, as install.json keeps them, and every connection with a
    /// token file. What install.json lacks of one, its address or its project, comes from its token file; nothing is
    /// written.
    /// </summary>
    public void Know(IEnumerable<GmailChoice> connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        lock (gate)
        {
            foreach (var connection in connections)
            {
                var account = Named(connection.Name);
                states.TryAdd(account.Name, new State { Email = connection.Email, Project = connection.Project });
            }

            foreach (var name in store.Names())
            {
                var account = Named(name);
                Recall(account, StateOf(account));
            }
        }
    }

    /// <summary>
    /// True when removing the connection <paramref name="name"/> would take something the user gave beyond its name,
    /// address and project: a kept client or a login in brain-gmail's directory, or, as <paramref name="registered"/>
    /// says, a registration. Only a connection with none of them goes without asking.
    /// </summary>
    // navarone: 0000298
    public bool AsksFirst(string name, bool registered)
    {
        if (registered)
        {
            return true;
        }

        return store.Names().Contains(Named(name).Name);
    }

    /// <summary>
    /// Claims the connection <paramref name="name"/> for its removal, so nothing else works on it meanwhile; one the
    /// installer works on already, such as one being checked, is refused.
    /// </summary>
    public void Removing(string name)
    {
        var account = Named(name);
        lock (gate)
        {
            var state = StateOf(account);
            Busy(account, state);
            state.Busy = BeingRemoved;
        }

        changed();
    }

    /// <summary>Gives back a connection claimed for its removal that stays, as when its registrations could not be removed.</summary>
    public void Release(string name)
    {
        var account = Named(name);
        lock (gate)
        {
            if (states.TryGetValue(account.Name, out var state) && state.Busy == BeingRemoved)
            {
                state.Busy = null;
            }
        }

        changed();
    }

    /// <summary>
    /// Removes the connection <paramref name="name"/>, claimed with <see cref="Removing"/>: its client and token go from
    /// brain-gmail's directory, and the installer no longer knows it. Its registrations and its entry in install.json
    /// are the caller's to remove. One not claimed is refused. Returns the path of each file it deleted.
    /// </summary>
    public IReadOnlyList<string> Remove(string name)
    {
        var account = Named(name);
        IReadOnlyList<string> deleted;
        lock (gate)
        {
            if (!states.TryGetValue(account.Name, out var state) || state.Busy != BeingRemoved)
            {
                throw new InstallerException($"{account.Name} is not being removed");
            }

            deleted = store.Remove(account);
            states.Remove(account.Name);
        }

        changed();
        return deleted;
    }

    /// <summary>
    /// Moves the tokens out of the directory that held them before, and returns what to tell the user, line by line.
    /// </summary>
    public IReadOnlyList<string> MoveFormer()
    {
        var found = store.Move();
        changed();
        return found.Said(store.Directory);
    }

    /// <summary>The connection <paramref name="name"/> as install.json keeps it.</summary>
    public GmailChoice Remembered(string name)
    {
        var account = Named(name);
        lock (gate)
        {
            var state = StateOf(account);
            return new GmailChoice(account.Name, state.Email, state.Project);
        }
    }

    /// <summary>Takes the OAuth client in <paramref name="json"/>, the file Google let the user download, for the connection <paramref name="name"/>.</summary>
    public void Client(string name, string json) => Take(name, () => OAuthClient.Parse(json, "the client JSON"));

    /// <summary>Takes the OAuth client <paramref name="id"/> and <paramref name="secret"/>, as the user copied them, for the connection <paramref name="name"/>.</summary>
    public void Client(string name, string id, string secret) => Take(name, () => OAuthClient.Pasted(id, secret));

    /// <summary>Opens the console page <paramref name="page"/> in the user's browser, as the connection's account and on its project.</summary>
    public void OpenConsole(string name, string page)
    {
        var account = Named(name);
        Uri opened;
        lock (gate)
        {
            opened = ConsoleOf(StateOf(account)).Page(page);
        }

        machine.Open(opened);
    }

    /// <summary>Opens the page that fixes the connection's last refusal, such as the one that enables the Gmail API.</summary>
    public void OpenFix(string name)
    {
        var account = Named(name);
        Uri? page;
        lock (gate)
        {
            page = Fix(StateOf(account));
        }

        if (page is null)
        {
            throw new InstallerException($"Google named no page that fixes {account.Name}");
        }

        machine.Open(page);
    }

    /// <summary>
    /// Runs Google's consent for <paramref name="name"/>, opening it in the user's browser with the connection's account
    /// preselected. A login as another account, or by an address another name holds, is refused and stores nothing; any
    /// other token is stored and the connection checked, which opens the page that fixes it when Gmail refuses.
    /// </summary>
    // navarone: 0000283
    public async Task Login(string name, CancellationToken cancel)
    {
        var account = Named(name);
        OAuthClient client;
        string email;
        string project;
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        lock (gate)
        {
            var state = StateOf(account);
            Busy(account, state);
            var given = state.Email;
            var inProject = state.Project;
            if (given is null || inProject is null)
            {
                throw new InstallerException($"give {account.Name} its Google account and Cloud project first");
            }

            email = given;
            project = inProject;
            client = StoredClient(account, state) ?? throw new InstallerException($"{account.Name} has no OAuth client yet: create one and give it first");
            state.Busy = Waiting;
            state.Login = waiting;
            state.Cancelled = false;
            state.Problem = null;
        }

        changed();
        var stored = false;
        try
        {
            waiting.CancelAfter(LoginWait);
            var grant = await new GoogleOAuth(http, time).Login(account, client, email, Consent, waiting.Token).ConfigureAwait(false);
            stored = await Keep(account, client, grant, email, project, waiting.Token).ConfigureAwait(false);
        }
        catch (PluginException refused)
        {
            Failed(account, Refused(account, refused));
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            Failed(account, NeverBack(account));
        }
        finally
        {
            lock (gate)
            {
                StateOf(account).Login = null;
            }

            Idle(account);
        }

        if (stored)
        {
            await Try(name, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Whether any connection has a login waiting on Google, which holds the installer until it ends.</summary>
    public bool LoginWaiting()
    {
        lock (gate)
        {
            return states.Values.Any(state => state.Login is not null);
        }
    }

    /// <summary>Cancels the login of <paramref name="name"/> that waits on Google, which frees the section; nothing is stored.</summary>
    public void Cancel(string name)
    {
        var account = Named(name);
        lock (gate)
        {
            var state = StateOf(account);
            if (state.Login is not { } login)
            {
                throw new InstallerException($"{account.Name} has no login waiting on Google");
            }

            state.Cancelled = true;
            login.Cancel();
        }
    }

    /// <summary>
    /// The user says done: a token Google refused or a grant without read-only mail runs the consent again, and any
    /// other connection is checked again.
    /// </summary>
    public async Task Done(string name, CancellationToken cancel)
    {
        var account = Named(name);
        Health? health;
        lock (gate)
        {
            health = StateOf(account).Check?.Health;
        }

        if (health is Health.TokenRevoked or Health.ScopeMissing)
        {
            await Login(name, cancel).ConfigureAwait(false);
            return;
        }

        await Try(name, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the connection <paramref name="name"/>, as <see cref="Check"/> does, and opens the page that enables the
    /// Gmail API when that is what it lacks, so the user can fix it and press done.
    /// </summary>
    public async Task Try(string name, CancellationToken cancel)
    {
        await Check(name, cancel).ConfigureAwait(false);
        Uri? page = null;
        lock (gate)
        {
            var state = StateOf(Named(name));
            if (state.Check?.Health == Health.ApiDisabled)
            {
                page = Fix(state);
            }
        }

        if (page is not null)
        {
            machine.Open(page);
        }
    }

    /// <summary>
    /// Checks the connection <paramref name="name"/> and keeps what it found; nothing opens. A connection whose Google
    /// account and Cloud project are not given yet is not checked and does not work: its token is read for no address
    /// the user named. A token that reads another address than the connection's, or one another name holds, goes.
    /// </summary>
    public async Task<ConnectionCheck> Check(string name, CancellationToken cancel)
    {
        var account = Named(name);
        string? email;
        lock (gate)
        {
            var state = StateOf(account);
            if (!HasAccount(state))
            {
                return new ConnectionCheck(Health.Failed, null, "give its Google account and Cloud project first");
            }

            Busy(account, state);
            state.Busy = "checking";
            email = state.Email;
        }

        changed();
        ConnectionCheck check;
        try
        {
            check = await Connection.Check(account, store, email, http, time, cancel).ConfigureAwait(false);
        }
        finally
        {
            Idle(account);
        }

        lock (gate)
        {
            var state = StateOf(account);
            state.Check = check;
            if (check.Health is Health.Duplicate or Health.WrongAccount)
            {
                store.Logout(account);
                state.Problem = Mismatched(check, email);
            }
        }

        changed();
        return check;
    }

    /// <summary>True when the last check of <paramref name="name"/> found it working.</summary>
    public bool Works(string name)
    {
        lock (gate)
        {
            return StateOf(Named(name)).Check?.Health == Health.Working;
        }
    }

    /// <summary>Every connection as the window shows it; <paramref name="registered"/> asks Claude Code and brain whether a connection is registered with them.</summary>
    // navarone: 0000252
    public GmailView View(Func<string, bool> registered)
    {
        ArgumentNullException.ThrowIfNull(registered);
        var views = new List<ConnectionView>();
        foreach (var name in Names())
        {
            var account = Named(name);
            lock (gate)
            {
                views.Add(ViewOf(account, StateOf(account), registered(account.Name)));
            }
        }

        return new GmailView(views, store.Directory, store.Former());
    }

    private ConnectionView ViewOf(Account account, State state, bool registered)
    {
        var check = state.Check;
        var health = "unchecked";
        if (check is not null)
        {
            health = HealthName(check.Health);
        }

        var console = ConsoleOf(state);
        var client = StoredClient(account, state);
        var (step, detail) = Step(account, state);
        return new ConnectionView(
            account.Name,
            SchemeOf(account.Name),
            account.Server,
            state.Email,
            state.Project,
            check?.Address ?? store.AddressOf(account),
            health,
            detail,
            step,
            Fix(state)?.AbsoluteUri,
            state.Busy is not null,
            state.Login is not null,
            client?.Id,
            registered,
            AsksFirst(account.Name, registered),
            Stages(account, state, client is not null, registered),
            console.Page(GoogleConsole.Project).AbsoluteUri,
            console.Steps(),
            console.Troubles());
    }

    /// <summary>
    /// Where the connection stands: each stage done that is, the first not done failed or next, and every other not
    /// done still to come. A stage past the first not done can be done: a connection registered in an earlier install
    /// is registered before this run checked it.
    /// </summary>
    private List<StageView> Stages(Account account, State state, bool hasClient, bool registered)
    {
        var stages = new (string Id, string Title, bool Done)[]
        {
            ("account", "Google account and Cloud project", HasAccount(state)),
            ("client", "OAuth client", hasClient),
            ("login", "Log in", store.Has(account)),
            ("check", "Gmail reads", state.Check?.Health == Health.Working),
            ("register", "Registered with Claude Code and brain", registered),
        };
        var first = Array.FindIndex(stages, stage => !stage.Done);
        var next = Failing(state) ? "failed" : "next";
        var views = new List<StageView>();
        for (var at = 0; at < stages.Length; at++)
        {
            var standing = "done";
            if (at == first)
            {
                standing = next;
            }

            if (!stages[at].Done && at > first)
            {
                standing = "todo";
            }

            views.Add(new StageView(stages[at].Id, stages[at].Title, standing));
        }

        return views;
    }

    private static bool HasAccount(State state) => state.Email is not null && state.Project is not null;

    /// <summary>True when the connection's last step failed: a refused login, or a check that found it not working.</summary>
    private static bool Failing(State state)
    {
        if (state.Problem is not null)
        {
            return true;
        }

        return state.Check?.Health is not (null or Health.Working or Health.NoToken);
    }

    /// <summary>What the user does now for the connection, and what to tell him.</summary>
    // navarone: 0000270
    private (string Step, string Detail) Step(Account account, State state)
    {
        if (state.Busy is { } busy)
        {
            return ("busy", Busy(state, busy));
        }

        if (!HasAccount(state))
        {
            return ("account", "Give the address of the Google account this connection reads and the ID of the Cloud project its OAuth client lives in. No project yet: create one, signed in as that account, then give its ID.");
        }

        if (state.Problem is { } problem)
        {
            return ("login", problem.Text);
        }

        var check = state.Check;
        if (!store.Has(account))
        {
            if (StoredClient(account, state) is null)
            {
                return ("client", $"No OAuth client yet: create your own in {state.Project}, as the steps below say, then give its JSON or its ID and secret.");
            }

            return ("login", $"Log in: Google's account chooser opens in your browser with {state.Email} picked. Allow brain to read your mail, read-only.");
        }

        if (check is null)
        {
            return ("check", "Logged in. Check the connection to see whether it works.");
        }

        return check.Health switch
        {
            Health.Working => ("none", check.Detail),
            Health.ApiDisabled => ("api", $"The Gmail API is not enabled in {state.Project}. Enable it on the page that opened, then press Done."),
            Health.ScopeMissing => ("login", "The login did not grant read-only mail. Log in again and allow it."),
            Health.TokenRevoked => ("login", "Google refused the token: it was revoked or expired. Log in again."),
            _ => ("check", check.Detail),
        };
    }

    private static string Busy(State state, string busy)
    {
        if (state.Login is null)
        {
            return busy;
        }

        return $"{busy}: pick {state.Email} on Google's account chooser and allow read-only mail. When Google shows an error page instead of sending you back, cancel the login here; the errors below say what fixes each.";
    }

    // navarone: 0000263
    private static string HealthName(Health health) => health switch
    {
        Health.Working => Working,
        Health.NoToken => "no-token",
        Health.ApiDisabled => "api-disabled",
        Health.ScopeMissing => "scope-missing",
        Health.TokenRevoked => "token-revoked",
        Health.Duplicate => "duplicate",
        Health.WrongAccount => "wrong-account",
        _ => "failed",
    };

    /// <summary>A token that cannot be the connection's, told with what to do: log in as the right account, or name it otherwise.</summary>
    private static ConnectionProblem Mismatched(ConnectionCheck mismatch, string? email)
    {
        if (mismatch.Health == Health.WrongAccount)
        {
            var used = mismatch.Address;
            return new ConnectionProblem($"Google logged in {used}, not {email}, so nothing was kept. Log in again and pick {email} on Google's account chooser; when it is not listed, choose Use another account and sign in as {email}. When {used} is the account you mean, give the connection that address instead.");
        }

        return new ConnectionProblem(mismatch.Detail + ". Nothing was kept. Log in with another account, or use the other name.");
    }

    /// <summary>
    /// Takes the client <paramref name="read"/> gives and keeps it in brain-gmail's directory at once, refused before any
    /// login when it is not one Google would know or belongs to another project. The login of the same client stays; a
    /// login of another client goes, since Google gave its token to that client.
    /// </summary>
    private void Take(string name, Func<OAuthClient> read)
    {
        var account = Named(name);
        OAuthClient client;
        try
        {
            client = read();
        }
        catch (PluginException refused)
        {
            throw new InstallerException(refused.Message, refused);
        }

        lock (gate)
        {
            var state = StateOf(account);
            Busy(account, state);
            var project = state.Project ?? throw new InstallerException($"give {account.Name} the ID of its Cloud project first, so the installer can check the client is that project's");
            if (client.Project is { } belongs && belongs != project)
            {
                throw new InstallerException($"this client belongs to the Cloud project {belongs}, not {project}: give the client of {project}, or change the connection's project ID to {belongs}");
            }

            var stored = new StoredAccount(client.Id, client.Secret, null, null, project);
            var kept = store.Peek(account);
            if (kept is not null && kept.ClientId == client.Id)
            {
                stored = kept with { ClientSecret = client.Secret, Project = project };
            }

            store.Save(account, stored);
            state.Problem = null;
        }

        changed();
    }

    /// <summary>
    /// Keeps the token of a login, with its address and <paramref name="project"/>, only once Gmail's profile names
    /// <paramref name="email"/>, held by no other name. When it names another address, or does not answer, such as with
    /// its API not enabled, nothing is stored and the connection says why, with the page that fixes it.
    /// </summary>
    private async Task<bool> Keep(Account account, OAuthClient client, Grant grant, string email, string project, CancellationToken cancel)
    {
        string address;
        using (var tokens = new AccessTokens(account, store, new GoogleOAuth(http, time), time, grant.Access))
        {
            try
            {
                address = await new GmailApi(http, tokens).Address(cancel).ConfigureAwait(false);
            }
            catch (PluginException refused)
            {
                Failed(account, Unread(account, refused));
                return false;
            }
        }

        if (Connection.Mismatch(account, store, address, email) is { } mismatch)
        {
            Failed(account, Mismatched(mismatch, email));
            return false;
        }

        store.Save(account, new StoredAccount(client.Id, client.Secret, grant.Refresh, address, project));
        return true;
    }

    /// <summary>Gmail's profile did not answer a login, so whose token it is stays unknown: why, with the page that fixes it, as the account.</summary>
    private ConnectionProblem Unread(Account account, PluginException refused)
    {
        var check = Connection.Refusal(refused, null);
        lock (gate)
        {
            var state = StateOf(account);
            if (check.Health == Health.ApiDisabled && check.FixPage is { } page)
            {
                return new ConnectionProblem($"The Gmail API is not enabled in {state.Project}, so Gmail could not say which account logged in, and nothing was stored. Enable it on the page that fixes it, then log in again.", ConsoleOf(state).AsAccount(page));
            }
        }

        return new ConnectionProblem($"Gmail could not say which account logged in, so nothing was stored: {refused.Message}. Log in again.");
    }

    /// <summary>A refused login in words the user can act on: Google's own error with the page that fixes it, or what the login said.</summary>
    private ConnectionProblem Refused(Account account, PluginException refused)
    {
        lock (gate)
        {
            var console = ConsoleOf(StateOf(account));
            if (refused.SourceError is { } code && console.Explain(code) is { } trouble)
            {
                return new ConnectionProblem($"Google refused the login with {code}. {trouble.Says}", new Uri(trouble.Page));
            }
        }

        return new ConnectionProblem(refused.Message);
    }

    /// <summary>A login that never came back, cancelled or out of time, with the likeliest cause: an error page of Google's.</summary>
    private ConnectionProblem NeverBack(Account account)
    {
        lock (gate)
        {
            var state = StateOf(account);
            var why = "The login did not come back within ten minutes, and nothing was stored.";
            if (state.Cancelled)
            {
                why = "You cancelled the login, and nothing was stored.";
            }

            var likeliest = ConsoleOf(state).Explain(GoogleConsole.InvalidClient);
            if (likeliest is null)
            {
                return new ConnectionProblem(why);
            }

            return new ConnectionProblem($"{why} When Google showed an error page, its code says why; the likeliest is Error 401 invalid_client: {likeliest.Says} The other errors are below.", new Uri(likeliest.Page));
        }
    }

    /// <summary>The page that fixes the connection's last refusal, as its account: the login's, or else the check's.</summary>
    private static Uri? Fix(State state)
    {
        if (state.Problem is { } problem)
        {
            return problem.Fix;
        }

        if (state.Check?.FixPage is not { } page)
        {
            return null;
        }

        return ConsoleOf(state).AsAccount(page);
    }

    private static GoogleConsole ConsoleOf(State state) => new(state.Email, state.Project);

    /// <summary>
    /// The OAuth client kept for <paramref name="account"/>, or for another connection in the same Cloud project: one
    /// client serves every connection of its project.
    /// </summary>
    private OAuthClient? StoredClient(Account account, State state)
    {
        foreach (var name in store.Names().Prepend(account.Name))
        {
            var other = Account.Parse(name);
            var own = other.Name == account.Name;
            if (!own && !SameProject(other, state))
            {
                continue;
            }

            if (store.Peek(other) is { } stored)
            {
                return new OAuthClient(stored.ClientId, stored.ClientSecret);
            }
        }

        return null;
    }

    /// <summary>True when the connection <paramref name="other"/> names the project <paramref name="state"/> names; a connection that names none shares with none.</summary>
    private bool SameProject(Account other, State state)
    {
        if (state.Project is null)
        {
            return false;
        }

        if (!states.TryGetValue(other.Name, out var theirs))
        {
            return false;
        }

        return theirs.Project == state.Project;
    }

    /// <summary>
    /// Fills the address and project <paramref name="state"/> lacks from the token file of <paramref name="account"/>; no
    /// token file fills nothing.
    /// </summary>
    private void Recall(Account account, State state)
    {
        var stored = store.Peek(account);
        if (stored is null)
        {
            return;
        }

        state.Email ??= stored.Address;
        state.Project ??= stored.Project;
    }

    /// <summary>Refuses to change a connection the installer works on now, such as one whose login waits on Google.</summary>
    private static void Busy(Account account, State state)
    {
        if (state.Busy is { } busy)
        {
            throw new InstallerException($"{account.Name} is {busy} already");
        }
    }

    private State StateOf(Account account)
    {
        if (!states.TryGetValue(account.Name, out var state))
        {
            state = new State();
            states[account.Name] = state;
        }

        return state;
    }

    /// <summary>Hands the login's consent page to the user's browser.</summary>
    private Task Consent(Uri page)
    {
        machine.Open(page);
        return Task.CompletedTask;
    }

    private void Failed(Account account, ConnectionProblem problem)
    {
        lock (gate)
        {
            StateOf(account).Problem = problem;
        }
    }

    private void Idle(Account account)
    {
        lock (gate)
        {
            StateOf(account).Busy = null;
        }

        changed();
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex Address();

    [GeneratedRegex("^[a-z][a-z0-9-]{4,28}[a-z0-9]$")]
    private static partial Regex ProjectId();

    private sealed class State
    {
        public string? Email { get; set; }

        public string? Project { get; set; }

        public ConnectionCheck? Check { get; set; }

        public string? Busy { get; set; }

        public CancellationTokenSource? Login { get; set; }

        public bool Cancelled { get; set; }

        public ConnectionProblem? Problem { get; set; }
    }
}
