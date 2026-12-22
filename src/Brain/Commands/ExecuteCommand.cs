using Brain.Code;

namespace Brain.Commands;

/// <summary>
/// <c>brain execute</c>: an agent in a brain code session gives the user commands to run, as one JSON document on stdin,
/// which brain code's window draws in the conversation as commands he can click. It checks the document first and
/// refuses a bad one with every problem it has, before anything reaches the window. It never waits: it prints that the
/// commands wait for the user's click and returns. Nothing runs until he clicks; a click runs them one at a time in a new
/// terminal of the session's project, and the server sends a command that failed, with its exit code and the last of its
/// output, to the session as his next message. It works only inside a brain code session, as <c>brain ask</c> does.
/// </summary>
internal static class ExecuteCommand
{
    public const string Name = "execute";
    private static readonly string Usage = Help.UsageOf(Name);

    public static int Run(BrainEnv env, IReadOnlyList<string> arguments)
    {
        Options.Parse(arguments).Expect(0, Usage);
        if (env.CodeSession is not { } session || env.CodeProject is not { } project)
        {
            throw new BrainException("brain execute works only in a session of brain code's window; outside one, give the user the commands in prose");
        }

        var document = ExecuteContract.Read(env.In.ReadToEnd());
        var given = SessionCall.Post(env, project, "/api/key/execute", new CodeExecuteIn(session, document), CodeJson.Default.CodeExecuteIn, CodeJson.Default.CodeExecuteOut, "brain code's window is not running, so nobody can run them; give the user the commands in prose");
        env.Out.WriteLine($"brain execute: your commands {given.Id} wait for the user's click in brain code's window. Go on with your work: when one fails, its command, its exit code and the last of its output come to you as his next message; when they all succeed, nothing comes.");
        return ExitCodes.Ok;
    }
}
