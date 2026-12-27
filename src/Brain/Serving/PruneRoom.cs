using System.Globalization;
using Brain.Children;
using Brain.Conversations;
using Brain.Pruning;

namespace Brain.Serving;

/// <summary>
/// The Prune tab's side of brain serve: one scope's queue at a time, the user's keeps, and the chat with the open agent
/// about each candidate. Unlike a window's chat, a prune chat keeps what was said, per candidate, as a trail in the
/// scope's <see cref="PruneQueue.Cache"/>, so the user leaves a candidate and comes back to the same talk, across a
/// restart too. An agent lives while its candidate is talked about: starting one for another candidate stops every
/// prune agent that is idle, with nothing running under it, and when the user comes back, a new agent starts from what
/// the trail kept. Every write the agent stages waits for the user's yes in node review.
/// </summary>
internal sealed class PruneRoom(BrainEnv env, TimeProvider time)
{
    /// <summary>The tab the window registers Prune under, which the registry marks.</summary>
    public const string Tab = ":prune";

    private const int MaxSaid = 32 * 1024;
    private const string ChatsDir = "chats";
    private const string TrailExtension = ".md";

    /// <summary>How long a window waits on a chat that does not change before it asks again.</summary>
    private static readonly TimeSpan LongPoll = TimeSpan.FromSeconds(20);

    private readonly Lock gate = new();

    /// <summary>Each candidate's live agent, by its ref.</summary>
    private readonly Dictionary<string, OpenAgent> agents = new(StringComparer.Ordinal);
    private bool closed;

    public PruneView List(string scope)
    {
        var queue = Queue(scope);
        return View(queue, queue.Now());
    }

    public PruneView Run(PruneRequest request)
    {
        var queue = Queue(request.Scope);
        return View(queue, queue.Run(time.GetUtcNow()));
    }

    public PruneView Keep(PruneKeepRequest request)
    {
        var queue = Queue(request.Scope);
        return View(queue, queue.Keep(Slug(request.Slug), request.Mode ?? string.Empty));
    }

    /// <summary>The chat about one candidate. With <paramref name="seen"/>, the version a window last drew, it waits first until it changes past it.</summary>
    public PruneChatView Chat(string scope, string slug, long? seen = null)
    {
        var queue = Queue(scope);
        var reference = queue.RefOf(Slug(slug));
        var agent = Live(reference);
        if (agent is not null && seen is { } version)
        {
            agent.WaitPast(version, LongPoll);
        }

        return ChatView(queue, slug, agent);
    }

    /// <summary>
    /// The user's words about one candidate, sent to its agent. When it has none alive, one starts, seeded with the
    /// candidate, its reason and what was said about it before. Talking about one candidate stops every prune agent of
    /// another that is idle.
    /// </summary>
    // navarone: 0000341
    public PruneChatView Say(PruneSayRequest request)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        BrainException.ThrowIf(text.Length == 0 ? "say something first" : null);
        BrainException.ThrowIf(text.Length > MaxSaid ? $"a prune chat's words are at most {MaxSaid} characters" : null);
        var queue = Queue(request.Scope);
        var slug = Slug(request.Slug);
        var node = queue.Node(slug) ?? throw new BrainException($"no node {queue.RefOf(slug)}");
        var reference = queue.RefOf(slug);
        foreach (var idle in TakeIdle(reference))
        {
            idle.Stop();
        }

        lock (gate)
        {
            BrainException.ThrowIf(closed ? "brain serve is stopping; say it again in the window it opens" : null);
            if (Live(reference) is not { } agent)
            {
                agent = Start(queue, node);
                agents[reference] = agent;
            }

            agent.Say(text, []);
            return ChatView(queue, slug, agent);
        }
    }

    /// <summary>The registry's prune agents, the oldest first, with what runs under each.</summary>
    public IReadOnlyList<AgentEntry> Entries()
    {
        List<KeyValuePair<string, OpenAgent>> live;
        lock (gate)
        {
            live = [.. agents.Where(pair => pair.Value.Alive).OrderBy(pair => pair.Value.Started)];
        }

        return [.. live.Select(pair => new AgentEntry(Tab, AgentEntry.Prune, pair.Key, pair.Key, pair.Value.Model, pair.Value.Effort, pair.Value.Started, pair.Value.Running()))];
    }

    /// <summary>Ends every prune agent and starts no more: brain serve stops. What they said is kept.</summary>
    public void StopAll()
    {
        List<OpenAgent> ended;
        lock (gate)
        {
            closed = true;
            ended = [.. agents.Values];
            agents.Clear();
        }

        foreach (var agent in ended)
        {
            agent.Stop();
        }
    }

    /// <summary>
    /// What the agent reads before the user's first words about a candidate: what prune is, the scope and its truth,
    /// the candidate's file with the reason it was picked, and what was said about it before.
    /// </summary>
    public static string Seed(ScopePlace place, string reference, string file, string reason, IReadOnlyList<Phase> before, string words)
    {
        var truth = place.Kind switch
        {
            ScopeNames.Personal => "the user",
            ScopeNames.Global => "the world",
            _ => "the code, in the repo you run in",
        };
        var earlier = before.Count == 0
            ? string.Empty
            : "\n\nWhat you and the user said about this node before, in an earlier talk:\n\n<trail>\n" + string.Concat(before.Select(Trail.Render)).Trim() + "\n</trail>";
        return $"""
        brain serve started you for prune in brain's window. Prune keeps brain correct: the user goes through the nodes of one scope that need a look, one at a time, and talks with you about the one in view. What you write is drawn as markdown, mermaid included.

        The scope is {place.Name}, and its truth is {truth}: check the node against it. The node in view is {reference}. Prune picked it because: {reason}

        Every change to the graph goes through the brain CLI as always: you stage the write, and the user answers it in node review. Keeping the node as it is, is the user's click on the prune page, never yours.

        <node>
        {file.Trim()}
        </node>{earlier}

        The user:


        """ + words;
    }

    private PruneQueue Queue(string? scope) => new(env, scope ?? string.Empty, Algorithms.All);

    private static string Slug(string? slug)
    {
        var named = slug ?? string.Empty;
        BrainException.ThrowIf(Slugs.IsValid(named) ? null : $"{named} is no node's slug");
        return named;
    }

    private OpenAgent? Live(string reference)
    {
        lock (gate)
        {
            return agents.TryGetValue(reference, out var agent) && agent.Alive ? agent : null;
        }
    }

    /// <summary>
    /// Takes out every agent of another candidate than <paramref name="reference"/> that neither answers nor has
    /// anything running under it, for the caller to stop outside the gate. One that ended answers nothing and runs
    /// nothing, so it is taken out too.
    /// </summary>
    private List<OpenAgent> TakeIdle(string reference)
    {
        var idle = new List<OpenAgent>();
        lock (gate)
        {
            foreach (var (other, agent) in agents.ToList())
            {
                if (other == reference)
                {
                    continue;
                }

                var busy = agent.Talk().Working || agent.Running().Count > 0;
                if (busy)
                {
                    continue;
                }

                agents.Remove(other);
                idle.Add(agent);
            }
        }

        return idle;
    }

    private OpenAgent Start(PruneQueue queue, Node node)
    {
        var reference = queue.RefOf(node.Slug);
        var trail = TrailOf(queue, node.Slug);
        var before = Trail.Read(trail);
        var reason = queue.Picked(node.Slug)?.Reason ?? "it was a candidate when the user opened it; no algorithm picks it any more.";
        var file = NodeRenderer.Render(node);
        var (model, effort) = BrainSettings.Read(env.Home).Chat;
        var place = new RunPlace(Tab, AgentEntry.Prune, reference, reference);
        var start = new AgentStart(place, model, effort, before, words => Seed(queue.Place, reference, file, reason, before, words), phase => Trail.Append(trail, phase));
        var agent = OpenAgent.Start(start, env.Claude, queue.Place.Repo, time);
        env.Err.WriteLine(string.Create(CultureInfo.InvariantCulture, $"brain serve: agent {agent.Pid} for prune on {reference}"));
        return agent;
    }

    private static string TrailOf(PruneQueue queue, string slug) => Path.Combine(queue.Cache, ChatsDir, slug + TrailExtension);

    private static PruneChatView ChatView(PruneQueue queue, string slug, OpenAgent? agent)
    {
        var talk = agent?.Talk() ?? new AgentTalk(Trail.Read(TrailOf(queue, slug)), Working: false, Activity: null, Problem: null, Version: 0);
        return new PruneChatView(queue.Place.Name, slug, talk.Phases, talk.Working, talk.Activity, talk.Problem, talk.Version);
    }

    private static PruneView View(PruneQueue queue, PruneState state) =>
        new(
            state.Scope,
            state.Ran,
            [.. state.Candidates.Select(candidate => new CandidateView(
                queue.RefOf(candidate.Node.Slug),
                candidate.Node.Slug,
                candidate.Node.Title,
                candidate.Node.Field(FieldNames.Kind),
                candidate.Algorithm,
                candidate.Reason))],
            state.KeptForNow,
            state.NotNagged,
            state.NagMonths,
            state.NotCommitted);
}

/// <summary>
/// One scope's prune as the window draws it: when it last ran, null before the first run, the candidates in order, how
/// many keeps hold a node out for now and how many don't nag, the months a don't nag lasts, and why a keep is not
/// committed when it is not.
/// </summary>
internal sealed record PruneView(string Scope, DateTimeOffset? Ran, IReadOnlyList<CandidateView> Candidates, int KeptForNow, int NotNagged, int NagMonths, string? NotCommitted);

/// <summary>A candidate as the window lists it: its ref and slug, its title and kind, the algorithm that picked it and why.</summary>
internal sealed record CandidateView(string Ref, string Slug, string? Title, string? Kind, string Algorithm, string Reason);

/// <summary>The chat about one candidate: what was said, whether the agent answers and the tool it runs, why it stopped when it did, and the version a window waits past.</summary>
internal sealed record PruneChatView(string Scope, string Slug, IReadOnlyList<Phase> Phases, bool Working, string? Activity, string? Problem, long Version);

/// <summary>Runs one scope's prune again.</summary>
internal sealed record PruneRequest(string? Scope);

/// <summary>Keeps a candidate of a scope, for-now or dont-nag.</summary>
internal sealed record PruneKeepRequest(string? Scope, string? Slug, string? Mode);

/// <summary>The user's words about one candidate of a scope.</summary>
internal sealed record PruneSayRequest(string? Scope, string? Slug, string? Text);
