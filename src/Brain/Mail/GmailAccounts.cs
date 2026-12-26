using Brain.Plugins;

namespace Brain.Mail;

/// <summary>
/// How a Gmail account is named, in one place: the account <c>work</c> is read through the connector scheme
/// <c>gmail-work</c>, whose server is <c>brain-gmail-work</c>. The plugin gives its server the same name from its side.
/// </summary>
internal static class GmailAccounts
{
    /// <summary>What a reader is told to do about an account with no login that works, and about none registered.</summary>
    public const string Connect = "./install.sh opens the installer; its Gmail section connects an account";

    private const string SchemePrefix = "gmail-";

    public static readonly PluginSource Source = new("brain-gmail", "brain mail", "Gmail", "account", Connect);

    /// <summary>The scheme of an account's refs, such as <c>gmail-work</c>.</summary>
    public static string Scheme(string account) => SchemePrefix + account;
}
