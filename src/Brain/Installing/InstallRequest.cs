namespace Brain.Installing;

/// <summary>
/// What one install is asked for: the data repo, the permission mode, where each part of the harness links, and which
/// of the user's own CLAUDE.md and settings.json it keeps. With <see cref="Harness"/>, the <see cref="Parts"/> named,
/// all of them when null, link there and the rest to the installed harness. Without it, empty <see cref="Parts"/> link
/// every part to the installed harness, and null keeps each part linked to the checkout it links to now.
/// <see cref="Kept"/> names the files of the user's own it keeps, CLAUDE.md or settings.json; the rest it replaces.
/// </summary>
internal sealed record InstallRequest(string BrainHome, string Mode, string? Harness, IReadOnlyList<string>? Parts, IReadOnlyCollection<string> Kept);
