namespace BlazorBlueprint.Primitives.Utilities;

/// <summary>
/// Generates component ids that are the same in the prerendered markup and in the interactive
/// render that replaces it.
///
/// <see cref="IdGenerator"/> cannot do this: its counter is static, so it keeps climbing for the
/// life of the process and the two passes never agree. That matters because ids cross the boundary
/// between them — a floating surface opened before the circuit connects reports its result against
/// the id it was rendered with, and the interactive pass has to recognise it. When the ids differ
/// the report is dropped without a trace.
///
/// This provider is registered per scope, and Blazor gives the prerender and the circuit a scope
/// each. Both start counting at zero and walk the same component tree in the same order, so both
/// arrive at the same ids.
/// </summary>
public sealed class ComponentIdProvider
{
    private readonly Dictionary<string, int> counters = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the next id for a prefix, counting from zero within this scope.
    /// </summary>
    /// <param name="prefix">The id prefix, e.g. <c>popover</c>.</param>
    /// <returns>An id of the form <c>prefix-{n}</c>, stable across the two render passes.</returns>
    public string NextId(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        counters.TryGetValue(prefix, out var current);
        var next = current + 1;
        counters[prefix] = next;

        return $"{prefix}-{next.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
