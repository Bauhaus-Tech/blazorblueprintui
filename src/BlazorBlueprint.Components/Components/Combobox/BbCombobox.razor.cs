using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace BlazorBlueprint.Components;

/// <summary>
/// A searchable combobox component that enables users to filter and select from a list of options.
/// Supports two modes: Options mode (data-driven) and Compositional mode (ChildContent with ComboboxItem children).
/// </summary>
/// <typeparam name="TValue">The type of the selected value.</typeparam>
/// <remarks>
/// <para>
/// The Combobox component combines autocomplete functionality with a dropdown interface.
/// It internally composes Popover, Command, and Button components to provide a searchable
/// selection experience.
/// </para>
/// <para>
/// Features:
/// - Generic type support for flexible data binding
/// - Two-way binding with @bind-Value
/// - Search/filter functionality (case-insensitive)
/// - Single selection with toggle behavior
/// - Check icon for selected item
/// - Empty state when no matches found
/// - Keyboard navigation support
/// - Accessibility: ARIA attributes, keyboard support
/// - Dual mode: Options for simple lists, ChildContent with ComboboxItem for rich rendering
/// </para>
/// </remarks>
/// <example>
/// <code>
/// &lt;!-- Options mode --&gt;
/// &lt;Combobox TValue="string"
///           Options="frameworkOptions"
///           @bind-Value="selectedFramework"
///           Placeholder="Select framework..."
///           SearchPlaceholder="Search framework..."
///           EmptyMessage="No framework found." /&gt;
///
/// &lt;!-- Compositional mode --&gt;
/// &lt;Combobox TValue="string" @bind-Value="selectedFramework"
///           Placeholder="Select framework..." SearchPlaceholder="Search..."&gt;
///     &lt;ComboboxItem TValue="string" Value="blazor" Text="Blazor"&gt;Blazor&lt;/ComboboxItem&gt;
/// &lt;/Combobox&gt;
/// </code>
/// </example>
public partial class BbCombobox<TValue> : ComponentBase, IAsyncDisposable
{
    [Inject] private IBbLocalizer Localizer { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";

    // ── P3b: JS-owned selection plumbing (Options mode) ────────────────────
    // The portal id, surfaced by the shared PopoverContent, so the downward push can address the
    // JS engine. Stable value keys (index-based) map back to options on a valueChanged notify.
    private string? _portalId;
    private readonly Dictionary<string, SelectOption<TValue>> _optionByKey = new(StringComparer.Ordinal);
    // The Value captured at first render — the frozen source for the initial data-bb-selected marker
    // (§298). JS owns the marker after mount; C# never re-renders it from live Value.
    private bool _initialValueCaptured;
    private TValue? _initialValue;
    // Frozen trigger-label baseline captured at first render (§1.2). C# emits these constants
    // forever so a re-render never clobbers what JS wrote; JS owns the live label thereafter and the
    // downward push reconciles programmatic changes.
    private string? _frozenDisplayText;
    private string _frozenPlaceholderShown = "true";
    // Whether selection is JS-owned: Options mode AND local filtering. External-search Combobox
    // (SearchQueryChanged wired → PassthroughFilter) keeps the C#-owned selection path end to end,
    // so JS must NOT also own it — otherwise a click fires both paths (double selection + checkmark
    // clobber). Mirrors the plan's rule that the JS listeners skip external mode (§294).
    private bool _jsOwnedSelection;
    // Value-comparison echo-guard for the downward push (§2.7): what JS currently reflects. A notify
    // sets it (JS already applied the change); any other divergence pushes down to JS exactly once.
    private TValue? _lastReflectedValue;
    private bool _applyingNotification;
    private IJSObjectReference? _managerModule;

    private string ItemKey(int index) => $"{Id}-opt-{index}";

    private FieldIdentifier _fieldIdentifier;
    private EditContext? _editContext;
    private static readonly Func<CommandItemMetadata, string, bool> PassthroughFilter = (_, _) => true;
    private Func<CommandItemMetadata, string, bool>? _filterFunction;
    private string? _selectedDisplayTextCache;

    // ShouldRender tracking fields
    private bool _parametersChanged;
    private bool _lastIsOpen;
    private IEnumerable<SelectOption<TValue>>? _lastOptions;
    private TValue? _lastValue;
    private bool _lastDisabled;
    private string _lastSearchQuery = string.Empty;

    // Bypass for ShouldRender when the trigger needs to pick up a freshly-registered
    // display text for the current selection. ComboboxItem children register their text on
    // initial render via the hidden registration pass, but that happens after the trigger's
    // first render — so RegisterItem arrives once the render-skipping state has already
    // settled and must force a follow-up render.
    private bool _triggerTextDirty;

    protected override bool ShouldRender()
    {
        if (_parametersChanged || _triggerTextDirty)
        {
            _parametersChanged = false;
            _triggerTextDirty = false;
            _lastIsOpen = _isOpen;
            _lastValue = Value;
            _lastDisabled = Disabled;
            _lastSearchQuery = SearchQuery;
            _lastOptions = Options;
            return true;
        }

        if (_isOpen != _lastIsOpen
            || !EqualityComparer<TValue>.Default.Equals(Value, _lastValue)
            || Disabled != _lastDisabled
            || SearchQuery != _lastSearchQuery
            || !ReferenceEquals(Options, _lastOptions))
        {
            _lastIsOpen = _isOpen;
            _lastValue = Value;
            _lastDisabled = Disabled;
            _lastSearchQuery = SearchQuery;
            _lastOptions = Options;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Gets or sets the cascaded EditContext from a parent EditForm.
    /// </summary>
    [CascadingParameter]
    private EditContext? CascadedEditContext { get; set; }

    /// <summary>
    /// Gets or sets the collection of options to display in the combobox.
    /// When provided, uses Options mode (data-driven). When null, uses Compositional mode (ChildContent).
    /// </summary>
    [Parameter]
    public IEnumerable<SelectOption<TValue>>? Options { get; set; }

    /// <summary>
    /// Gets or sets the child content for compositional mode.
    /// Use ComboboxItem components as children for rich item rendering.
    /// Only used when Options is null.
    /// </summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <summary>
    /// Gets or sets the currently selected value.
    /// </summary>
    [Parameter]
    public TValue? Value { get; set; }

    /// <summary>
    /// Gets or sets the callback that is invoked when the selected value changes.
    /// </summary>
    [Parameter]
    public EventCallback<TValue?> ValueChanged { get; set; }

    /// <summary>
    /// Gets or sets an expression that identifies the bound value.
    /// </summary>
    [Parameter]
    public Expression<Func<TValue?>>? ValueExpression { get; set; }

    /// <summary>
    /// Gets or sets the placeholder text shown in the button when no item is selected.
    /// </summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>
    /// Gets or sets the display text shown in the trigger when a value is preselected
    /// via <see cref="Value"/> in compositional mode and no matching
    /// <c>BbComboboxItem</c> has registered yet.
    /// </summary>
    /// <remarks>
    /// Compositional items now register their text on initial render (via a hidden
    /// registration pass), so the trigger resolves a pre-bound <see cref="Value"/> without
    /// this in the common case. Set it only when the matching item isn't present in the
    /// markup at first render — e.g. the selection is loaded asynchronously and added later —
    /// so the trigger can still show a caption in the meantime. Options mode never needs this;
    /// it resolves text synchronously from the <see cref="Options"/> collection. A registered
    /// item always wins over this hint, so re-registration (e.g. Text updated by the parent)
    /// still corrects stale captions.
    /// </remarks>
    [Parameter]
    public string? SelectedItemText { get; set; }

    /// <summary>
    /// Gets or sets the placeholder text shown in the search input.
    /// </summary>
    [Parameter]
    public string? SearchPlaceholder { get; set; }

    /// <summary>
    /// Gets or sets the message displayed when no items match the search.
    /// </summary>
    [Parameter]
    public string? EmptyMessage { get; set; }

    private string EffectivePlaceholder => Placeholder ?? Localizer["Combobox.Placeholder"];
    private string EffectiveSearchPlaceholder => SearchPlaceholder ?? Localizer["Combobox.SearchPlaceholder"];
    private string EffectiveEmptyMessage => EmptyMessage ?? Localizer["Combobox.EmptyMessage"];

    /// <summary>
    /// Gets or sets the current search query text.
    /// Use with <see cref="SearchQueryChanged"/> for two-way binding to react to filter changes,
    /// e.g. for server-side filtering or loading additional data.
    /// </summary>
    /// <remarks>
    /// When the popover closes, the search query is reset to <see cref="string.Empty"/> and
    /// <see cref="SearchQueryChanged"/> is invoked so the consumer can reload its default dataset
    /// (e.g. initial top-N results) for the next open.
    /// </remarks>
    [Parameter]
    public string SearchQuery { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the callback that is invoked when the search query changes.
    /// </summary>
    [Parameter]
    public EventCallback<string> SearchQueryChanged { get; set; }

    /// <summary>
    /// Gets or sets additional CSS classes to apply to the combobox container.
    /// </summary>
    [Parameter]
    public string? Class { get; set; }

    /// <summary>
    /// Gets or sets whether the combobox is disabled.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets whether the combobox is required.
    /// </summary>
    [Parameter]
    public bool Required { get; set; }

    /// <summary>
    /// Gets or sets the ID(s) of the element(s) that describe this combobox for accessibility.
    /// </summary>
    [Parameter]
    public string? AriaDescribedBy { get; set; }

    /// <summary>
    /// Gets or sets the width of the popover content.
    /// </summary>
    /// <remarks>
    /// Defaults to "w-[200px]". Can be overridden with Tailwind classes.
    /// Ignored when MatchTriggerWidth is true.
    /// </remarks>
    [Parameter]
    public string PopoverWidth { get; set; } = "w-[200px]";

    /// <summary>
    /// Gets or sets whether to match the dropdown width to the trigger element width.
    /// When true, PopoverWidth is ignored.
    /// </summary>
    [Parameter]
    public bool MatchTriggerWidth { get; set; }

    /// <summary>
    /// Gets or sets how the dropdown chooses its side. <see cref="FloatingFlipBehavior.Auto"/> (default)
    /// opens below and flips up when space is tight; <see cref="FloatingFlipBehavior.BottomOnly"/> pins
    /// it below (recommended on cramped/mobile viewports so it can't flip off the top of the page).
    /// </summary>
    [Parameter]
    public FloatingFlipBehavior FlipBehavior { get; set; } = FloatingFlipBehavior.Auto;

    private PopoverSide _flipSide => FlipBehavior.Resolve().Side;
    private bool _flipEnabled => FlipBehavior.Resolve().Flip;

    /// <summary>
    /// Gets or sets the callback invoked when the user scrolls near the bottom of the dropdown list.
    /// Use this to load additional items for infinite scroll scenarios (e.g. paging through large datasets).
    /// </summary>
    /// <remarks>
    /// Typically used together with <see cref="IsLoading"/> to prevent duplicate requests
    /// and show a loading indicator while more items are being fetched.
    /// </remarks>
    [Parameter]
    public EventCallback OnLoadMore { get; set; }

    /// <summary>
    /// Gets or sets whether additional items are currently being loaded.
    /// When true, a loading spinner is shown at the bottom of the dropdown list and
    /// <see cref="OnLoadMore"/> is suppressed until loading completes.
    /// </summary>
    [Parameter]
    public bool IsLoading { get; set; }

    /// <summary>
    /// Gets or sets a message displayed at the bottom of the dropdown list when all items have been loaded.
    /// Only shown when <see cref="IsLoading"/> is false. Set to <c>null</c> or empty to hide.
    /// </summary>
    [Parameter]
    public string? EndOfListMessage { get; set; }

    /// <summary>
    /// Gets or sets CSS classes applied to the trigger when the dropdown is open.
    /// Default is <c>"bg-accent text-accent-foreground"</c>.
    /// Set to <c>null</c> or empty to disable the active style.
    /// The <b>default</b> accent is applied via a <c>data-[state=open]:</c> variant keyed on the
    /// JS-owned trigger <c>data-state</c> (P6), so it appears instantly with the 0-RTT open; a
    /// <b>custom</b> value stays C# state-driven (may lag one round trip under high latency).
    /// </summary>
    [Parameter]
    public string? ActiveClass { get; set; } = DefaultActiveClass;

    private const string DefaultActiveClass = "bg-accent text-accent-foreground";
    private const string DefaultActiveStateClass =
        "data-[state=open]:bg-accent data-[state=open]:text-accent-foreground";

    // Default accent → instant/freeze-safe CSS variant; custom accent → C# state-driven (may lag one
    // round trip); null/empty → disabled. Preserves ActiveClass's existing contracts.
    private string? ActiveStateClass =>
        ActiveClass == DefaultActiveClass ? DefaultActiveStateClass
        : _isOpen && !string.IsNullOrEmpty(ActiveClass) ? ActiveClass
        : null;

    /// <summary>
    /// Tracks whether the popover is currently open.
    /// </summary>
    private bool _isOpen { get; set; }

    /// <summary>
    /// Whether the next controlled close should return focus to the trigger. Set true on
    /// selection (intentional close) and reset on open. Bound to the popover's RestoreFocusOnClose.
    /// </summary>
    private bool _restoreFocusOnClose;

    /// <summary>
    /// Item text registry for compositional mode display text lookup.
    /// </summary>
#pragma warning disable CS8714 // TValue may be null but dictionary keys are non-null in practice
    private readonly Dictionary<TValue, string> _itemTextRegistry = new(EqualityComparer<TValue>.Default);
#pragma warning restore CS8714

    /// <summary>
    /// Gets a unique identifier for this combobox instance.
    /// </summary>
    private string Id { get; set; } = $"combobox-{Guid.NewGuid():N}";

    /// <summary>
    /// Validates required parameters.
    /// </summary>
    protected override void OnParametersSet()
    {
        _parametersChanged = true;
        base.OnParametersSet();

        // Filter out null options for safety (Options mode only)
        Options = Options?.Where(o => o != null);

        // P3b: capture the frozen initial Value once (the source for data-bb-selected) and seed the
        // echo-guard so the initial frozen markers need no downward push.
        if (!_initialValueCaptured)
        {
            _initialValueCaptured = true;
            _initialValue = Value;
            _lastReflectedValue = Value;
            // Lock the frozen label baseline. Options-mode display text resolves synchronously from
            // Options, so first render is a correct baseline; JS owns the label from here.
            _frozenDisplayText = SelectedDisplayText;
            _frozenPlaceholderShown = Value is null ? "true" : "false";
        }

        // Rebuild the value-key registry from the same sequence the @foreach renders, so a
        // valueChanged notify resolves its key back to the option (and the downward push finds it).
        _optionByKey.Clear();
        if (Options is not null)
        {
            var i = 0;
            foreach (var option in Options)
            {
                _optionByKey[ItemKey(i)] = option;
                i++;
            }
        }

        // When the consumer handles filtering externally via SearchQueryChanged,
        // bypass the Command's internal text filter to avoid double-filtering and race conditions.
        _filterFunction = SearchQueryChanged.HasDelegate ? PassthroughFilter : null;

        // JS owns selection only for local (non-external) Options mode.
        _jsOwnedSelection = Options is not null && !SearchQueryChanged.HasDelegate;

        if (CascadedEditContext != null && ValueExpression != null)
        {
            _editContext = CascadedEditContext;
            _fieldIdentifier = FieldIdentifier.Create(ValueExpression);
        }
    }

    /// <summary>
    /// Gets the display text for the currently selected item. Resolution order:
    /// Options (Options mode) → registered items (Compositional mode) →
    /// caller-supplied <see cref="SelectedItemText"/> (fallback when no matching item is in
    /// the markup yet) → cached text from the last user selection → placeholder.
    /// </summary>
    private string SelectedDisplayText
    {
        get
        {
            if (Value is null)
            {
                return EffectivePlaceholder;
            }

            // Options mode: synchronous lookup from the Options collection.
            var selectedOption = Options?.FirstOrDefault(o => EqualityComparer<TValue>.Default.Equals(o.Value, Value));
            if (selectedOption is not null)
            {
                return selectedOption.Text;
            }

            // Compositional mode: a registered item wins over the caller-provided hint so
            // that re-registration (e.g. Text updated by the parent) corrects stale captions.
            if (_itemTextRegistry.GetValueOrDefault(Value) is { } registryText)
            {
                return registryText;
            }

            // Caller-provided initial text — fallback when the selected value has no matching
            // item in the markup yet (e.g. the selection is loaded asynchronously).
            if (!string.IsNullOrEmpty(SelectedItemText))
            {
                return SelectedItemText;
            }

            // Last-resort: cached text from a previous user selection, which survives
            // Options array changes during async filtering (e.g. selected option filtered
            // out of current results).
            return _selectedDisplayTextCache ?? EffectivePlaceholder;
        }
    }

    /// <summary>
    /// Handles the open state change of the popover.
    /// Resets search query when the popover closes.
    /// The search input is focused JS-side on reveal via <c>data-autofocus</c> — no interop here.
    /// </summary>
    /// <param name="isOpen">Whether the popover is now open.</param>
    private async Task HandleOpenChanged(bool isOpen)
    {
        _isOpen = isOpen;
        if (isOpen)
        {
            // Default to NOT restoring focus; only a selection-close opts in (see HandleSelect).
            // This keeps click-outside dismissal leaving focus where the user clicked.
            _restoreFocusOnClose = false;
        }
        if (!isOpen)
        {
            // Reset search query and notify the consumer so it can reload
            // the default dataset (e.g. initial top-N results) for the next open.
            SearchQuery = string.Empty;
            await SearchQueryChanged.InvokeAsync(string.Empty);
        }
    }

    /// <summary>
    /// Handles the search query change from the inner Command component.
    /// </summary>
    private async Task HandleSearchQueryChanged(string query)
    {
        SearchQuery = query;
        await SearchQueryChanged.InvokeAsync(query);
    }

    /// <summary>
    /// Handles item selection with toggle behavior.
    /// </summary>
    /// <param name="option">The option that was selected.</param>
    private async Task HandleSelect(SelectOption<TValue> option)
    {
        // Toggle behavior: if already selected, deselect
        var newValue = EqualityComparer<TValue>.Default.Equals(Value, option.Value) ? default : option.Value;

        // Cache display text so it survives async Options changes where
        // the selected option may no longer be in the current results.
        _selectedDisplayTextCache = newValue is not null ? option.Text : null;

        Value = newValue;
        await ValueChanged.InvokeAsync(newValue);

        if (_editContext != null && ValueExpression != null && _fieldIdentifier.FieldName != null)
        {
            _editContext.NotifyFieldChanged(_fieldIdentifier);
        }

        // Close the popover after selection — an intentional close, so return focus to the
        // trigger (the popover content unmounts; without this, focus is lost to <body> and the
        // next Tab restarts from the top of the document).
        _restoreFocusOnClose = true;
        _isOpen = false;
    }

    /// <summary>
    /// JS→C# value bridge (P3b, §2.7): the floating engine raises this on a <c>valueChanged</c>
    /// notify for Options-mode selection. JS has already updated the item markers, the trigger label
    /// and closed the panel; C# mirrors the authoritative result (the clicked item's key, or
    /// <c>null</c> to clear). The echo-guard is primed so the resulting re-render pushes nothing back.
    /// </summary>
    private async Task HandleValueNotified(string? key)
    {
        _applyingNotification = true;
        try
        {
            TValue? newValue;
            if (key != null && _optionByKey.TryGetValue(key, out var option))
            {
                newValue = option.Value;
                _selectedDisplayTextCache = option.Text;
            }
            else
            {
                newValue = default;
                _selectedDisplayTextCache = null;
            }

            Value = newValue;
            await ValueChanged.InvokeAsync(newValue);

            if (_editContext != null && ValueExpression != null && _fieldIdentifier.FieldName != null)
            {
                _editContext.NotifyFieldChanged(_fieldIdentifier);
            }

            // JS already closed the panel on select; keep C# open-state in sync.
            _isOpen = false;
        }
        finally
        {
            _lastReflectedValue = Value;
            _applyingNotification = false;
        }
    }

    /// <summary>
    /// Downward push (P3b, §2.7): when Value diverges from what JS reflects — an external change
    /// (form reset, programmatic set), never a JS notify — reconcile the JS-owned markers and label
    /// with one fire-and-forget <c>applyValueState</c>. A no-op when they already agree.
    /// </summary>
    private async Task MaybePushValueStateAsync()
    {
        if (!_jsOwnedSelection || _applyingNotification || _portalId == null)
        {
            return;
        }
        if (EqualityComparer<TValue?>.Default.Equals(Value, _lastReflectedValue))
        {
            return;
        }

        string? key = null;
        string? label = null;
        if (Value is not null)
        {
            foreach (var kv in _optionByKey)
            {
                if (EqualityComparer<TValue>.Default.Equals(kv.Value.Value, Value))
                {
                    key = kv.Key;
                    label = kv.Value.Text;
                    break;
                }
            }

            if (key == null)
            {
                // Value has no matching option in the current set (e.g. filtered out) — leave JS as
                // is; the cached display text still drives SelectedDisplayText on the C# side.
                _lastReflectedValue = Value;
                return;
            }
        }

        _lastReflectedValue = Value;
        try
        {
            _managerModule ??= await JS.InvokeAsync<IJSObjectReference>("import", ManagerModulePath);
            await _managerModule.InvokeVoidAsync("applyValueState", _portalId, key, label);
        }
        catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException)
        {
            // Circuit disconnect / module-load failure: JS self-heals on the next interaction.
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await MaybePushValueStateAsync();
    }

    /// <summary>
    /// Checks if an option is currently selected.
    /// </summary>
    /// <param name="option">The option to check.</param>
    /// <returns>True if the option is selected; otherwise, false.</returns>
    private bool IsSelected(SelectOption<TValue> option) => EqualityComparer<TValue>.Default.Equals(Value, option.Value);

    /// <summary>
    /// Disposes the imported floating-manager module reference used by the downward push.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_managerModule != null)
        {
            try
            {
                await _managerModule.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException)
            {
                // Expected during circuit disconnect.
            }
            _managerModule = null;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Gets the CSS class for the combobox container.
    /// </summary>
    private static string ContainerClass => "relative";

    /// <summary>
    /// Gets the CSS class for the button element (styled like ButtonVariant.Outline).
    /// </summary>
    private string ButtonCssClass => ClassNames.cn(
        "inline-flex items-center justify-between rounded-md text-sm font-medium",
        "transition-colors focus-visible:outline-none",
        "disabled:opacity-50 disabled:pointer-events-none",
        "border border-input bg-background hover:bg-accent hover:text-accent-foreground",
        ActiveStateClass,
        "h-10 px-3",
        string.IsNullOrWhiteSpace(Class) ? PopoverWidth : null,
        Class
    );

    // ── Compositional mode support (used by ComboboxItem) ──────────────

    /// <summary>
    /// Registers an item's value and display text for trigger display text lookup.
    /// Called by ComboboxItem on initialization and on parameter cascade.
    /// </summary>
    internal void RegisterItem(TValue value, string text)
    {
        if (value is null)
        {
            return;
        }

        // Only mark dirty when the text genuinely changed — without this guard the
        // OnParametersSet-side RegisterItem call would queue a render on every parent
        // cascade because identical text is re-registered each cycle.
        var textChanged = !_itemTextRegistry.TryGetValue(value, out var existing)
            || !string.Equals(existing, text, StringComparison.Ordinal);

        _itemTextRegistry[value] = text;

        // If the registered item is the current selection and its display text actually
        // changed (covers first-mount and Text-updates), re-render so the trigger picks
        // up the new caption. Registration happens after the trigger's first render (the
        // hidden registration pass mounts children later in the same initial render cycle),
        // so without this the trigger would stay on the placeholder.
        if (textChanged && EqualityComparer<TValue>.Default.Equals(value, Value))
        {
            _triggerTextDirty = true;
            StateHasChanged();
        }
    }

    /// <summary>
    /// Unregisters an item's value from the text registry.
    /// Called by ComboboxItem on disposal.
    /// </summary>
    internal void UnregisterItem(TValue value)
    {
        if (value is not null)
        {
            _itemTextRegistry.Remove(value);
        }
    }

    /// <summary>
    /// Checks if a value is currently selected.
    /// Used by ComboboxItem to render the check icon.
    /// </summary>
    internal bool IsValueSelected(TValue? value) =>
        EqualityComparer<TValue>.Default.Equals(Value, value);

    /// <summary>
    /// Handles item selection from a ComboboxItem child component.
    /// Constructs a SelectOption and delegates to HandleSelect.
    /// </summary>
    internal async Task HandleItemSelected(TValue value, string text) =>
        await HandleSelect(new SelectOption<TValue>(value, text));
}
