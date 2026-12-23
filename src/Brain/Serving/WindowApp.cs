namespace Brain.Serving;

/// <summary>
/// The two windows brain serve opens, each an application of its own: brain ui's, for the daily work, and brain
/// maintenance's, for what is not. There is at most one window of each kind, and a window of one kind never closes one
/// of the other.
/// </summary>
internal enum WindowApp
{
    Ui,
    Maintenance,
}
