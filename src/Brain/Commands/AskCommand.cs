using Brain.Code;

namespace Brain.Commands;

/// <summary>
/// <c>brain ask</c>: an agent in a brain code session asks the user questions, as one JSON document on stdin, which
/// brain code's window shows as questions. It checks the document first and refuses a bad one with every problem it
/// has, before anything reaches the window. The user may always answer a question in his own words, with or without an
/// option. An ask that waits blocks until the user answered every question, then prints his answers, or that he closed
/// them unanswered; one that does not prints that the questions wait and returns at once, and the server sends his
/// answers to the session as his next message once he gives them. It works only inside a brain code session, which its
/// server names to it through <see cref="CodeSession.AskVariable"/>, in the window of the project it names through
/// <see cref="CodeSession.ProjectVariable"/>.
/// </summary>
internal static class AskCommand
{
    public const string Name = "ask";
    private static readonly string Usage = Help.UsageOf(Name);

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        Options.Parse(arguments).Expect(0, Usage);
        if (env.CodeSession is not { } session || env.CodeProject is not { } project)
        {
            throw new BrainException("brain ask works only in a session of brain code's window; outside one, ask the user in prose");
        }

        var document = AskContract.Read(env.In.ReadToEnd());
        // An ask that waits waits on the server as long as the user takes to answer.
        var answer = SessionCall.Post(env, project, "/api/key/ask", new CodeQuestionsIn(session, document), CodeJson.Default.CodeQuestionsIn, CodeJson.Default.CodeQuestionsOut, "brain code's window is not running, so nobody can answer; ask the user in prose");
        if (answer.Answers is { } answers)
        {
            env.Out.Write(answers);
            return ExitCodes.Ok;
        }

        env.Out.WriteLine($"brain ask: your questions {answer.Id} wait for the user in brain code's window. Go on with your work: his answers come to you as his next message, whenever he gives them.");
        return ExitCodes.Ok;
    }
}
