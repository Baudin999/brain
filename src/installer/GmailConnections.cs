using Brain.Gmail;

namespace BrainInstaller;

/// <summary>One step of creating the OAuth client in Google Cloud: the page it happens on and what to click there.</summary>
internal sealed record ConsoleStep(string Id, string Title, string Page, string Click);

/// <summary>
/// One Gmail connection as the window shows it: its local name, the scheme and server that name becomes, its address
/// once known, its health, what the user does now and the page that does it, whether the installer works on it now,
/// and whether it is registered.
/// </summary>
internal sealed record ConnectionView(string Name, string Scheme, string Server, string? Address, string Health, string Detail, string Step, string? FixPage, bool Busy, bool HasClient, bool Registered);

/// <summary>The Gmail section: every connection, and the steps of creating an OAuth client.</summary>
internal sealed record GmailView(IReadOnlyList<ConnectionView> Connections, IReadOnlyList<ConsoleStep> Console, string Store);

/// <summary>
/// The guided Gmail setup. A connection has a local name, lowercase and hyphens, such as <c>work</c>, which becomes the
/// scheme <c>gmail-&lt;name&gt;</c> and the server <c>brain-gmail-&lt;name&gt;</c>. With no OAuth client yet, the
/// window walks the user through creating his own in his own Google Cloud project and takes the client JSON he
/// downloaded; with no token it runs the login, opening Google's consent page itself; then it checks the connection,
/// which reads and stores the account's address and makes one call to Gmail. On each refusal it opens the page that
/// fixes it, or runs the consent again, and checks again when the user says done. Only a working connection is
/// registered. The tokens stay in brain-gmail's own directory, mode 0600, never in install.json.
/// </summary>
internal sealed class GmailConnections(AccountStore store, HttpClient http, TimeProvider time, IMachine machine, Action changed)
{
    public const string Working = "working";
    private static readonly TimeSpan LoginWait = TimeSpan.FromMinutes(10);

    /// <summary>The steps of creating the OAuth client, in the order the user takes them.</summary>
    public static readonly ConsoleStep[] Console =
    [
        new("project", "Create a Google Cloud project", "https://console.cloud.google.com/projectcreate",
            "Name it brain, press Create, and keep it selected at the top of the console for the next steps."),
        new("api", "Enable the Gmail API", "https://console.cloud.google.com/apis/library/gmail.googleapis.com",
            "Press Enable."),
        new("consent", "Set up the consent screen", "https://console.cloud.google.com/auth/overview",
            "Press Get started, name the app brain and give your address. For a Google Workspace account pick Internal. For a personal Gmail account pick External, add your address as a test user under Audience, and press Publish app there: Google expires the tokens of an app in Testing after 7 days. Google warns the app is unverified; it is your own, so continue."),
        new("scope", "Allow read-only mail", "https://console.cloud.google.com/auth/scopes",
            "Press Add or remove scopes, filter on gmail.readonly, tick https://www.googleapis.com/auth/gmail.readonly, press Update, then Save."),
        new("client", "Create the client", "https://console.cloud.google.com/auth/clients/create",
            "Pick Desktop app as the application type, name it brain, press Create, then Download JSON. Pick that file below."),
    ];

    private readonly Lock gate = new();
    private readonly Dictionary<string, State> states = new(StringComparer.Ordinal);

    /// <summary>The account <paramref name="name"/> names, refused unless it is lowercase-hyphenated.</summary>
    public static Account Named(string name)
    {
        try
        {
            return Account.Parse(name);
        }
        catch (GmailException refused)
        {
            throw new InstallerException(refused.Message, refused);
        }
    }

    public static string SchemeOf(string name) => "gmail-" + name;

    public static string ServerOf(string name) => Named(name).Server;

    /// <summary>The connections: those with a token in the store, and those the choices or this run named.</summary>
    public IReadOnlyList<string> Names()
    {
        lock (gate)
        {
            return [.. store.Names().Union(states.Keys).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>Adds a connection named <paramref name="name"/>, with nothing behind it yet; a name taken is refused.</summary>
    public void Add(string name)
    {
        var account = Named(name);
        lock (gate)
        {
            if (states.ContainsKey(account.Name) || store.Has(account))
            {
                throw new InstallerException($"a connection named {account.Name} is there already");
            }

            states[account.Name] = new State();
        }

        changed();
    }

    /// <summary>Knows the connections <paramref name="names"/>, as install.json names them, without touching them.</summary>
    public void Know(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        lock (gate)
        {
            foreach (var name in names)
            {
                states.TryAdd(Named(name).Name, new State());
            }
        }
    }

    /// <summary>Takes the OAuth client in <paramref name="json"/>, the file Google let the user download, for the connection <paramref name="name"/>.</summary>
    public void Client(string name, string json)
    {
        var account = Named(name);
        OAuthClient client;
        try
        {
            client = OAuthClient.Parse(json, "the file you picked");
        }
        catch (GmailException refused)
        {
            throw new InstallerException(refused.Message, refused);
        }

        lock (gate)
        {
            StateOf(account).Client = client;
        }

        changed();
    }

    /// <summary>Opens the console page of the step <paramref name="step"/> in the user's browser.</summary>
    public void OpenConsole(string step)
    {
        var page = Console.FirstOrDefault(each => each.Id == step) ?? throw new InstallerException($"{step} is no step of creating the OAuth client");
        machine.Open(new Uri(page.Page));
    }

    /// <summary>Opens the page that fixes the connection's last refusal, such as the one that enables the Gmail API.</summary>
    public void OpenFix(string name)
    {
        var account = Named(name);
        Uri? page;
        lock (gate)
        {
            page = StateOf(account).Check?.FixPage;
        }

        if (page is null)
        {
            throw new InstallerException($"Google named no page that fixes {account.Name}");
        }

        machine.Open(page);
    }

    /// <summary>
    /// Runs Google's consent for <paramref name="name"/>, opening the consent page in the user's browser, stores the
    /// token Google grants and checks the connection, which opens the page that fixes it when Gmail refuses.
    /// </summary>
    public async Task Login(string name, CancellationToken cancel)
    {
        var account = Named(name);
        OAuthClient client;
        lock (gate)
        {
            var state = StateOf(account);
            if (state.Busy is not null)
            {
                throw new InstallerException($"{account.Name} is {state.Busy} already");
            }

            client = state.Client ?? StoredClient(account) ?? throw new InstallerException($"{account.Name} has no OAuth client yet: create one and pick its JSON first");
            state.Busy = "waiting for Google's consent in your browser";
            state.Problem = null;
        }

        changed();
        var stored = false;
        try
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            waiting.CancelAfter(LoginWait);
            var refresh = await new GoogleOAuth(http, time).Login(account, client, Consent, waiting.Token).ConfigureAwait(false);
            store.Save(account, new StoredAccount(client.Id, client.Secret, refresh));
            stored = true;
        }
        catch (GmailException refused)
        {
            Failed(account, refused.Message);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            Failed(account, "the consent did not come back within ten minutes; log in again");
        }
        finally
        {
            Idle(account);
        }

        if (stored)
        {
            await Try(name, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The user says done: a token Google refused or a grant without read-only mail runs the consent again, and any
    /// other connection is checked again.
    /// </summary>
    public async Task Done(string name, CancellationToken cancel)
    {
        var account = Named(name);
        string? health;
        lock (gate)
        {
            health = StateOf(account).Check?.Health.ToString();
        }

        if (health is nameof(Health.TokenRevoked) or nameof(Health.ScopeMissing))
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
        var check = await Check(name, cancel).ConfigureAwait(false);
        if (check.Health == Health.ApiDisabled && check.FixPage is { } page)
        {
            Open(page);
        }
    }

    /// <summary>
    /// Checks the connection <paramref name="name"/> and keeps what it found; nothing opens. A second name for an address
    /// is refused, and the token this name was given goes.
    /// </summary>
    public async Task<ConnectionCheck> Check(string name, CancellationToken cancel)
    {
        var account = Named(name);
        lock (gate)
        {
            StateOf(account).Busy = "checking";
        }

        changed();
        ConnectionCheck check;
        try
        {
            check = await Connection.Check(account, store, http, time, cancel).ConfigureAwait(false);
        }
        finally
        {
            Idle(account);
        }

        if (check.Health == Health.Duplicate)
        {
            store.Remove(account);
        }

        lock (gate)
        {
            StateOf(account).Check = check;
        }

        changed();
        return check;
    }

    /// <summary>Says the connection <paramref name="name"/> is registered, with what each registration said.</summary>
    public void Registered(string name, bool registered)
    {
        lock (gate)
        {
            StateOf(Named(name)).Registered = registered;
        }

        changed();
    }

    /// <summary>True when the last check of <paramref name="name"/> found it working.</summary>
    public bool Works(string name)
    {
        lock (gate)
        {
            return StateOf(Named(name)).Check?.Health == Health.Working;
        }
    }

    // navarone: 0000252
    public GmailView View()
    {
        var views = new List<ConnectionView>();
        foreach (var name in Names())
        {
            var account = Named(name);
            lock (gate)
            {
                views.Add(ViewOf(account, StateOf(account)));
            }
        }

        return new GmailView(views, Console, store.Directory);
    }

    private ConnectionView ViewOf(Account account, State state)
    {
        var hasClient = HasClient(account, state);
        var check = state.Check;
        var health = "unchecked";
        if (check is not null)
        {
            health = HealthName(check.Health);
        }

        var (step, detail) = Step(account, state);
        return new ConnectionView(account.Name, SchemeOf(account.Name), account.Server, check?.Address ?? store.AddressOf(account), health, detail, step, check?.FixPage?.AbsoluteUri, state.Busy is not null, hasClient, state.Registered);
    }

    /// <summary>What the user does now for the connection, and what to tell him.</summary>
    // navarone: 0000270
    private (string Step, string Detail) Step(Account account, State state)
    {
        if (state.Busy is { } busy)
        {
            return ("busy", busy);
        }

        if (state.Problem is { } problem)
        {
            return ("login", problem);
        }

        var check = state.Check;
        if (check?.Health == Brain.Gmail.Health.Duplicate)
        {
            return ("login", check.Detail + ". Log in with another account, or use the other name.");
        }

        if (!store.Has(account))
        {
            if (!HasClient(account, state))
            {
                return ("client", "No OAuth client yet: create your own in your own Google Cloud project, as below, and pick the JSON you downloaded.");
            }

            return ("login", "Log in: Google's consent page opens in your browser. Allow brain to read your mail, read-only.");
        }

        if (check is null)
        {
            return ("check", "Logged in. Check the connection to see whether it works.");
        }

        return check.Health switch
        {
            Brain.Gmail.Health.Working => ("none", check.Detail),
            Brain.Gmail.Health.ApiDisabled => ("api", "The Gmail API is not enabled in your Google Cloud project. Enable it on the page that opened, then press Done."),
            Brain.Gmail.Health.ScopeMissing => ("login", "The login did not grant read-only mail. Log in again and allow it."),
            Brain.Gmail.Health.TokenRevoked => ("login", "Google refused the token: it was revoked or expired. Log in again."),
            _ => ("check", check.Detail),
        };
    }

    private bool HasClient(Account account, State state) => state.Client is not null || StoredClient(account) is not null;

    private static string HealthName(Health health) => health switch
    {
        Brain.Gmail.Health.Working => Working,
        Brain.Gmail.Health.NoToken => "no-token",
        Brain.Gmail.Health.ApiDisabled => "api-disabled",
        Brain.Gmail.Health.ScopeMissing => "scope-missing",
        Brain.Gmail.Health.TokenRevoked => "token-revoked",
        Brain.Gmail.Health.Duplicate => "duplicate",
        _ => "failed",
    };

    /// <summary>The OAuth client a login of <paramref name="account"/> stored, or of any other account: one client serves every connection.</summary>
    private OAuthClient? StoredClient(Account account)
    {
        foreach (var name in store.Names().Prepend(account.Name))
        {
            var other = Account.Parse(name);
            if (!store.Has(other))
            {
                continue;
            }

            try
            {
                var stored = store.Load(other);
                return new OAuthClient(stored.ClientId, stored.ClientSecret);
            }
            catch (GmailException)
            {
                // A token file that does not read lends no client.
            }
        }

        return null;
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

    private void Open(Uri page) => machine.Open(page);

    /// <summary>Hands the login's consent page to the user's browser.</summary>
    private Task Consent(Uri page)
    {
        machine.Open(page);
        return Task.CompletedTask;
    }

    private void Failed(Account account, string problem)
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

    private sealed class State
    {
        public OAuthClient? Client { get; set; }

        public ConnectionCheck? Check { get; set; }

        public string? Busy { get; set; }

        public string? Problem { get; set; }

        public bool Registered { get; set; }
    }
}
