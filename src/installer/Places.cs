namespace BrainInstaller;

/// <summary>Where the installer finds the checkout it installs from, and keeps its own files.</summary>
internal static class Places
{
    /// <summary>
    /// The checkout the installer was built in: the nearest folder above <paramref name="from"/> that holds the harness
    /// and the bin/brain launcher. The installer installs only from a checkout, so none is a refusal.
    /// </summary>
    public static string Checkout(string from)
    {
        var checkout = Brain.CheckoutLayout.Above(from);
        if (checkout is null)
        {
            throw new InstallerException($"{from} lies in no checkout of brain; run ./install.sh from one");
        }

        return checkout;
    }

    /// <summary>
    /// The installer's own folder, <c>${XDG_STATE_HOME:-~/.local/state}/brain-installer</c>: its window's key, launch
    /// files, browser profile and log. It is not the data repo, which the install may not have made yet.
    /// </summary>
    public static string State(string userHome)
    {
        var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(state))
        {
            state = Path.Combine(userHome, ".local", "state");
        }

        return Path.Combine(state, "brain-installer");
    }
}
