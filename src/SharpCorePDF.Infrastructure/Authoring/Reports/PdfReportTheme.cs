namespace SharpCorePDF.Infrastructure.Authoring.Reports;

/// <summary>A named style token in a <see cref="PdfReportTheme"/>.</summary>
public sealed record PdfReportStyleToken
{
    /// <summary>Initializes a new instance of the <see cref="PdfReportStyleToken"/> record.</summary>
    /// <param name="name">The non-empty token name, unique in its theme.</param>
    /// <param name="overrides">The override layer applied on top of the token's base style.</param>
    /// <param name="baseToken">The token this token inherits from, or <see langword="null"/> to inherit the document style.</param>
    /// <exception cref="ArgumentNullException"><paramref name="overrides"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty, or <paramref name="baseToken"/> is set but empty.</exception>
    public PdfReportStyleToken(string name, PdfReportStyleOverride overrides, string? baseToken = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A theme token name must be a non-empty string.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(overrides);

        if (baseToken is not null && string.IsNullOrWhiteSpace(baseToken))
        {
            throw new ArgumentException("A token base name must be a non-empty string when it is set.", nameof(baseToken));
        }

        Name = name;
        Overrides = overrides;
        BaseToken = baseToken;
    }

    /// <summary>Gets the non-empty token name.</summary>
    public string Name { get; }

    /// <summary>Gets the override layer applied on top of the base style.</summary>
    public PdfReportStyleOverride Overrides { get; }

    /// <summary>Gets the token this token inherits from, or <see langword="null"/> to inherit the document style.</summary>
    public string? BaseToken { get; }
}

/// <summary>An immutable document theme: a document style and named style tokens that inherit from it.</summary>
/// <remarks>
/// <para>
/// A theme has no mutable global state. Each token states its overrides and optionally the token it
/// inherits from; a token without a base inherits <see cref="DocumentStyle"/>. Resolution walks the
/// inheritance chain from the base upward and applies the overrides of each layer deterministically:
/// document style, base tokens, then the token's own overrides. A later layer can also apply local
/// overrides with <see cref="Resolve(string?, PdfReportStyleOverride)"/> to model a table style, row
/// style, column style and cell style in that order.
/// </para>
/// <para>
/// A theme validates its tokens when it is created: duplicate names, missing base tokens and cycles
/// throw <see cref="ArgumentException"/> rather than failing at paint time.
/// </para>
/// </remarks>
public sealed class PdfReportTheme
{
    private readonly Dictionary<string, PdfReportStyleToken> tokens;

    /// <summary>Initializes a new instance of the <see cref="PdfReportTheme"/> class.</summary>
    /// <param name="documentStyle">The document style every token inherits unless it names another token; empty when omitted.</param>
    /// <param name="tokens">The named tokens; may be empty.</param>
    /// <exception cref="ArgumentException">A token is null, duplicated, names a missing base token or forms a cycle.</exception>
    public PdfReportTheme(
        PdfReportStyle? documentStyle = null,
        IEnumerable<PdfReportStyleToken>? tokens = null)
    {
        DocumentStyle = documentStyle ?? PdfReportStyle.Empty;
        this.tokens = new Dictionary<string, PdfReportStyleToken>(StringComparer.Ordinal);
        var ordered = new List<PdfReportStyleToken>();

        if (tokens is not null)
        {
            foreach (var token in tokens)
            {
                if (token is null)
                {
                    throw new ArgumentException("A theme cannot contain a null token.", nameof(tokens));
                }

                if (!this.tokens.TryAdd(token.Name, token))
                {
                    throw new ArgumentException($"The theme defines more than one token named '{token.Name}'.", nameof(tokens));
                }

                ordered.Add(token);
            }
        }

        foreach (var token in ordered)
        {
            if (token.BaseToken is { } baseToken && !this.tokens.ContainsKey(baseToken))
            {
                throw new ArgumentException(
                    $"The token '{token.Name}' inherits from '{baseToken}', which the theme does not define.",
                    nameof(tokens));
            }
        }

        foreach (var token in ordered)
        {
            ValidateChain(token, this.tokens, new HashSet<string>(StringComparer.Ordinal));
        }

        Tokens = ordered.AsReadOnly();
    }

    /// <summary>Gets the empty theme.</summary>
    public static PdfReportTheme Empty { get; } = new();

    /// <summary>Gets the document style.</summary>
    public PdfReportStyle DocumentStyle { get; }

    /// <summary>Gets the tokens in the order they were supplied.</summary>
    public IReadOnlyList<PdfReportStyleToken> Tokens { get; }

    /// <summary>Returns a theme with a different document style.</summary>
    /// <param name="documentStyle">The document style.</param>
    /// <returns>The new theme.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documentStyle"/> is <see langword="null"/>.</exception>
    public PdfReportTheme WithDocumentStyle(PdfReportStyle documentStyle)
    {
        ArgumentNullException.ThrowIfNull(documentStyle);
        return new PdfReportTheme(documentStyle, Tokens);
    }

    /// <summary>Returns a theme with a token added or replaced by name.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The new theme.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="token"/> is <see langword="null"/>.</exception>
    public PdfReportTheme WithToken(PdfReportStyleToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var updated = new List<PdfReportStyleToken>(Tokens.Count + 1);
        var replaced = false;

        foreach (var existing in Tokens)
        {
            if (string.Equals(existing.Name, token.Name, StringComparison.Ordinal))
            {
                updated.Add(token);
                replaced = true;
            }
            else
            {
                updated.Add(existing);
            }
        }

        if (!replaced)
        {
            updated.Add(token);
        }

        return new PdfReportTheme(DocumentStyle, updated);
    }

    /// <summary>Resolves a named token to a complete style.</summary>
    /// <param name="tokenName">The token name.</param>
    /// <returns>The resolved style.</returns>
    /// <exception cref="ArgumentException"><paramref name="tokenName"/> is empty or the theme does not define it.</exception>
    public PdfReportStyle Resolve(string tokenName)
    {
        if (string.IsNullOrWhiteSpace(tokenName))
        {
            throw new ArgumentException("A theme token name must be a non-empty string.", nameof(tokenName));
        }

        if (!tokens.TryGetValue(tokenName, out var resolvedToken))
        {
            throw new ArgumentException($"The theme does not define a token named '{tokenName}'.", nameof(tokenName));
        }

        var stack = new Stack<PdfReportStyleToken>();
        PdfReportStyleToken? current = resolvedToken;

        while (current is not null)
        {
            stack.Push(current);
            current = current.BaseToken is { } baseToken ? tokens[baseToken] : null;
        }

        var style = DocumentStyle;

        while (stack.Count > 0)
        {
            style = stack.Pop().Overrides.ApplyTo(style);
        }

        return style;
    }

    /// <summary>Resolves a token or the document style and applies local overrides on top.</summary>
    /// <param name="tokenName">The token name, or <see langword="null"/> to start from <see cref="DocumentStyle"/>.</param>
    /// <param name="overrides">The local overrides applied last; <see langword="null"/> means none.</param>
    /// <returns>The resolved style.</returns>
    /// <exception cref="ArgumentException"><paramref name="tokenName"/> is empty or not defined.</exception>
    public PdfReportStyle Resolve(string? tokenName, PdfReportStyleOverride? overrides)
    {
        var style = tokenName is null ? DocumentStyle : Resolve(tokenName);
        return style.Apply(overrides);
    }

    private static void ValidateChain(
        PdfReportStyleToken token,
        Dictionary<string, PdfReportStyleToken> tokens,
        HashSet<string> visiting)
    {
        if (!visiting.Add(token.Name))
        {
            throw new ArgumentException(
                $"The token '{token.Name}' is part of an inheritance cycle.",
                nameof(token));
        }

        if (token.BaseToken is { } baseToken)
        {
            ValidateChain(tokens[baseToken], tokens, visiting);
        }

        visiting.Remove(token.Name);
    }
}
