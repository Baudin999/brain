namespace Brain;

/// <summary>Reads a ref as written into a node ref, a typed ref or a connector ref.</summary>
internal static class Ref
{
    public const char Separator = ':';

    /// <summary>
    /// A prefix that is a typed ref kind makes a typed ref, and one that is a scheme of <paramref name="connectors"/> a
    /// connector ref; any other prefix names a node, in a scope or in a project registered under that name. brain init
    /// refuses a project name that is a scope, a kind or a scheme, and brain connector add a scheme that is any of those.
    /// </summary>
    public static IRef Parse(string text, Connectors connectors)
    {
        var colon = text.IndexOf(Separator, StringComparison.Ordinal);
        if (colon < 0)
        {
            return new NodeRef(text, Scope: null, text);
        }

        var prefix = text[..colon];
        var rest = text[(colon + 1)..];
        if (TypedRefKinds.IsKind(prefix))
        {
            return new TypedRef(text, prefix, rest);
        }

        if (connectors.Of(prefix) is { } connector)
        {
            return new ConnectorRef(text, connector, rest);
        }

        return new NodeRef(text, prefix, rest);
    }
}
