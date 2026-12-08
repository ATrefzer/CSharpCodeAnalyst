namespace CSharpCodeAnalyst.Cli;

/// <summary>
///     The parsed command line (<c>-flag</c> and <c>-key:value</c>, keys case-insensitive).
///     Matches the syntax of <c>CSharpCodeAnalyst.Linux</c> and the former headless mode of the
///     desktop app. Stray positional arguments fail loudly rather than being ignored silently.
/// </summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, string> _values;

    private Arguments(Dictionary<string, string> values)
    {
        _values = values;
    }

    public IEnumerable<string> Keys => _values.Keys;

    /// <exception cref="ArgumentException">An argument does not start with '-' or has no key.</exception>
    public static Arguments Parse(IEnumerable<string> args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var arg in args)
        {
            if (!arg.StartsWith('-') || arg.Length == 1)
            {
                throw new ArgumentException($"Unexpected argument '{arg}'. Arguments have the form -flag or -key:value.");
            }

            // Split at the first colon only: the value may be a Windows path ("C:\...") or contain
            // colons of its own.
            var colonIndex = arg.IndexOf(':');
            if (colonIndex == 1)
            {
                throw new ArgumentException($"Unexpected argument '{arg}'. Arguments have the form -flag or -key:value.");
            }

            if (colonIndex < 0)
            {
                values[arg[1..]] = string.Empty;
            }
            else
            {
                values[arg[1..colonIndex]] = arg[(colonIndex + 1)..];
            }
        }

        return new Arguments(values);
    }

    public bool Has(string key) => _values.ContainsKey(key);

    public string? Get(string key)
    {
        return _values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
    }
}
