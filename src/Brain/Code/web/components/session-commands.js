// A session's commands: the shared commands component, for the commands one brain execute of a session gave the user,
// in the conversation where they were given. actions.starting(session, executed) says whether his click is on its way,
// and actions.onRun(session, executed) runs them.
import { commandsView } from '/components/commands.js';

export function sessionCommandsView(session, executed, { starting, onRun }) {
  return commandsView(executed, {
    starting: starting(session, executed),
    onRun: () => onRun(session, executed),
  });
}
