using System.Web;

namespace BrainInstaller;

/// <summary>One step of creating the OAuth client in Google Cloud: the page it happens on, by its id and its address, and what to click there.</summary>
internal sealed record ConsoleStep(string Id, string Title, string Page, string Click);

/// <summary>An error Google shows for a login, by the code on its page, what it means and the page that fixes it, by its id and its address.</summary>
internal sealed record GoogleTrouble(string Code, string Says, string PageId, string Page);

/// <summary>
/// Google's Cloud console as one connection sees it: the account it is for, by its address, and the Cloud project its
/// OAuth client lives in. Every page opens as that account, <c>authuser=&lt;address&gt;</c>, never as the browser's
/// first account, and on that project, <c>project=&lt;id&gt;</c>, never on the one selected last. The address is used,
/// not the account's number, because the number changes as accounts sign in and out. It also says what each error
/// Google gives a login means for this account and project, and which page fixes it.
/// </summary>
internal sealed class GoogleConsole(string? email, string? project)
{
    public const string Project = "project";
    public const string Api = "api";
    public const string Consent = "consent";
    public const string Audience = "audience";
    public const string Scopes = "scope";
    public const string Client = "client";
    public const string Clients = "clients";

    /// <summary>Google's error for a client ID it does not know, and the likeliest cause of a login that never comes back.</summary>
    public const string InvalidClient = "invalid_client";

    private const string Console = "https://console.cloud.google.com/";

    /// <summary>The errors Google shows on its own page for a login, the likeliest first.</summary>
    private static readonly string[] ErrorPages = [InvalidClient, "access_denied", "org_internal", "admin_policy_enforced"];

    private static readonly Dictionary<string, string> Pages = new(StringComparer.Ordinal)
    {
        [Project] = "projectcreate",
        [Api] = "apis/library/gmail.googleapis.com",
        [Consent] = "auth/overview",
        [Audience] = "auth/audience",
        [Scopes] = "auth/scopes",
        [Client] = "auth/clients/create",
        [Clients] = "auth/clients",
    };

    /// <summary>The page <paramref name="id"/> names, as this account and on this project; a page this project needs is refused before it has one.</summary>
    // navarone: 0000285
    public Uri Page(string id)
    {
        if (!Pages.TryGetValue(id, out var path))
        {
            throw new InstallerException($"{id} is no page of the Google Cloud console the installer opens");
        }

        var query = HttpUtility.ParseQueryString(string.Empty);
        if (!string.IsNullOrEmpty(email))
        {
            query["authuser"] = email;
        }

        if (id != Project)
        {
            if (string.IsNullOrEmpty(project))
            {
                throw new InstallerException("give the connection its Cloud project ID first, so the console opens on it");
            }

            query["project"] = project;
        }

        return new UriBuilder(Console + path) { Query = query.ToString() }.Uri;
    }

    /// <summary><paramref name="page"/>, a page a Google error named, opened as this account.</summary>
    public Uri AsAccount(Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrEmpty(email))
        {
            return page;
        }

        var query = HttpUtility.ParseQueryString(page.Query);
        query["authuser"] = email;
        return new UriBuilder(page) { Query = query.ToString() }.Uri;
    }

    /// <summary>The steps of creating the OAuth client in the project, in the order the user takes them.</summary>
    public IReadOnlyList<ConsoleStep> Steps()
    {
        if (!Named)
        {
            return [];
        }

        return
        [
            Step(Api, "Enable the Gmail API", "Press Enable."),
            Step(Consent, "Set up the consent screen", $"Press Get started, name the app brain and give {email} as the support address. Pick Internal only when {email} is a Google Workspace account and {project} belongs to its organisation; else pick External, add {email} as a test user under Audience, and press Publish app there: Google expires the tokens of an app in Testing after 7 days. Google warns the app is unverified; it is your own, so continue."),
            Step(Scopes, "Allow read-only mail", "Press Add or remove scopes, filter on gmail.readonly, tick https://www.googleapis.com/auth/gmail.readonly, press Update, then Save."),
            Step(Client, "Create the client", "Pick Desktop app as the application type, name it brain and press Create. Google shows the client ID and secret once: download the JSON, or copy the two, and give them below."),
        ];
    }

    /// <summary>
    /// The errors Google shows on its own page, where the login never comes back from: the window lists them while a
    /// login waits and once it was cancelled. The first is the likeliest.
    /// </summary>
    public IReadOnlyList<GoogleTrouble> Troubles()
    {
        var troubles = new List<GoogleTrouble>();
        foreach (var code in ErrorPages)
        {
            if (Explain(code) is { } trouble)
            {
                troubles.Add(trouble);
            }
        }

        return troubles;
    }

    /// <summary>What Google's error <paramref name="code"/> means for this connection, with the page that fixes it, or null for a code the installer does not know.</summary>
    public GoogleTrouble? Explain(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (!Named)
        {
            return null;
        }

        if (Meaning(code) is not { } meaning)
        {
            return null;
        }

        return new GoogleTrouble(code, meaning.Says, meaning.Page, Page(meaning.Page).AbsoluteUri);
    }

    /// <summary>True when the account and the project are both named, which every step and explanation speaks of.</summary>
    private bool Named => !string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(project);

    // navarone: 0000286
    private (string Says, string Page)? Meaning(string code) => code switch
    {
        InvalidClient or "deleted_client" or "unauthorized_client" => ("Google does not know this client ID: check you copied it from the Clients page of your project, then give the client again.", Clients),
        "access_denied" => ($"Google did not grant the access: you pressed Cancel, or the app is in Testing and {email} is not one of its test users. Add {email} as a test user under Audience, or publish the app there, then log in again.", Audience),
        "org_internal" => ($"The consent screen of {project} is Internal, so only accounts of its own Google Workspace organisation may log in, and {email} is not one. Make it External under Audience, add {email} as a test user, then log in again.", Audience),
        "admin_policy_enforced" => ($"The Google Workspace admin of {email} does not let apps read its mail. Ask the admin to trust your client, or make the consent screen Internal in a project of the organisation, then log in again.", Audience),
        "invalid_scope" => ("Google refused the read-only mail scope: add gmail.readonly under Data access, then log in again.", Scopes),
        _ => null,
    };

    private ConsoleStep Step(string id, string title, string click) => new(id, title, Page(id).AbsoluteUri, click);
}
