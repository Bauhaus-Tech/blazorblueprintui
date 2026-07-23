namespace BlazorBlueprint.Primitives;

/// <summary>
/// Controls how a floating surface (Select, Combobox, MultiSelect, Popover, DropdownMenu, the date/
/// time/color pickers, …) chooses its vertical side relative to the trigger.
/// </summary>
/// <remarks>
/// <para>
/// By default a floating surface opens below the trigger and <b>flips</b> above it when there is not
/// enough space below (<see cref="Auto"/>). On a cramped viewport (e.g. mobile) this can flip the
/// surface above the page where its top — often the search input — is scrolled off-screen and
/// unreachable. Pinning it to one side (<see cref="BottomOnly"/> / <see cref="TopOnly"/>) prevents
/// that: the surface stays anchored to the trigger and its content scrolls internally instead.
/// </para>
/// </remarks>
public enum FloatingFlipBehavior
{
    /// <summary>
    /// Open below the trigger, flipping above it when space below is insufficient (the default,
    /// unchanged behavior).
    /// </summary>
    Auto,

    /// <summary>
    /// Always open below the trigger; never flip above it. Best on cramped viewports so the surface
    /// can never be pushed off the top of the page.
    /// </summary>
    BottomOnly,

    /// <summary>
    /// Always open above the trigger; never flip below it.
    /// </summary>
    TopOnly
}

/// <summary>
/// Maps a <see cref="FloatingFlipBehavior"/> to the underlying (<see cref="PopoverSide"/>, flip)
/// pair the floating primitives consume.
/// </summary>
public static class FloatingFlipBehaviorExtensions
{
    /// <summary>
    /// Resolves this behavior to a preferred side and whether the flip middleware is enabled.
    /// </summary>
    /// <param name="behavior">The flip behavior.</param>
    /// <param name="autoSide">The side to use for <see cref="FloatingFlipBehavior.Auto"/> — usually the
    /// component's default (<see cref="PopoverSide.Bottom"/>).</param>
    /// <returns>The preferred <see cref="PopoverSide"/> and whether flipping is allowed.</returns>
    public static (PopoverSide Side, bool Flip) Resolve(this FloatingFlipBehavior behavior, PopoverSide autoSide = PopoverSide.Bottom) =>
        behavior switch
        {
            FloatingFlipBehavior.BottomOnly => (PopoverSide.Bottom, false),
            FloatingFlipBehavior.TopOnly => (PopoverSide.Top, false),
            _ => (autoSide, true)
        };
}
