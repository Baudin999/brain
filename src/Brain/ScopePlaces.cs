namespace Brain;

/// <summary>
/// Where one scope keeps one kind of its things outside <c>graph/</c>: its name, as a conversation's ref starts with it,
/// its kind, the folder, the repo that holds the folder and that an agent for the scope works in, the project's or the
/// data repo, and why it cannot hold them when it cannot.
/// </summary>
internal sealed record ScopePlace(string Name, string Kind, string Dir, string Repo, string? Problem);

/// <summary>
/// Every scope keeps its conversations and its prune's keeps outside <c>graph/</c>, so lookup and check never see them.
/// Personal and global keep theirs in the data repo, under <c>conversations/personal</c> or <c>prune/global</c>; a
/// project in its <c>docs/brain</c>, as <c>docs/brain/conversations</c>, named by its name in projects.tsv.
/// </summary>
internal static class ScopePlaces
{
    public const string Conversations = "conversations";
    public const string Prune = "prune";

    /// <summary>Personal, global, then every project in projects.tsv, in its order, each with its folder named <paramref name="folder"/>.</summary>
    public static IReadOnlyList<ScopePlace> All(BrainEnv env, string folder) =>
        [Brain(env.Home, ScopeNames.Personal, folder), Brain(env.Home, ScopeNames.Global, folder), .. ProjectRegistry.All(env.Home).Select(project => Project(env, project, folder))];

    /// <summary>
    /// The place <paramref name="name"/> names, with its folder named <paramref name="folder"/>: personal, global, a
    /// project of projects.tsv, or project for the one in effect. Refuses a name that is none of them and a place that
    /// cannot hold the folder.
    /// </summary>
    // navarone: 0000343
    public static ScopePlace Named(BrainEnv env, string name, string folder)
    {
        var place = name switch
        {
            ScopeNames.Personal or ScopeNames.Global => Brain(env.Home, name, folder),
            ScopeNames.Project => InEffect(env, folder),
            _ => ProjectRegistry.Named(env.Home, name) is { } project
                ? Project(env, project, folder)
                : throw new BrainException($"{name} is not personal, global, project or a project in projects.tsv"),
        };
        BrainException.ThrowIf(place.Problem);
        return place;
    }

    private static ScopePlace InEffect(BrainEnv env, string folder)
    {
        var scope = ScopeResolver.InEffect(env).FirstOrDefault(scope => scope.Name == ScopeNames.Project)
            ?? throw new BrainException("no project scope is in effect here; name a project from projects.tsv");
        var name = ProjectRegistry.NameOf(env.Home, env.UserHome, scope.Repo!)
            ?? throw new BrainException($"{scope.Repo} is not in projects.tsv, so its {folder} would have no name; run brain init there");
        return Project(env, ProjectRegistry.Named(env.Home, name)!, folder);
    }

    private static ScopePlace Brain(string home, string name, string folder) =>
        new(name, name, Path.Combine(home, folder, name), home, Problem: null);

    private static ScopePlace Project(BrainEnv env, RegisteredProject project, string folder)
    {
        var root = project.Root(env.UserHome);
        var docs = ProjectScaffold.Root(root);
        var dir = Path.Combine(docs, folder);
        if (!Directory.Exists(root))
        {
            return new ScopePlace(project.Name, ScopeNames.Project, dir, root, $"project {project.Name} is not cloned here: {root}");
        }

        if (!Directory.Exists(ProjectScaffold.GraphDir(root)))
        {
            return new ScopePlace(project.Name, ScopeNames.Project, dir, root, $"project {project.Name} has no docs/brain; run brain init there");
        }

        return new ScopePlace(project.Name, ScopeNames.Project, dir, root, Problem: null);
    }
}
