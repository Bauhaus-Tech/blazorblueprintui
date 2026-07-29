using BlazorBlueprint.Primitives.Popover;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// P6 freeze contract for the non-AsChild Popover trigger (PLAN-JS-0-RTT.md P6). The plain
/// <c>&lt;button&gt;</c> trigger — shared by the generic Popover, Combobox and MultiSelect — is
/// JS-owned: it carries a <c>data-bb-trigger</c> marker (= the portal id) the delegated floating
/// engine keys on, and renders the open-state-varying attributes (<c>aria-expanded</c>,
/// <c>data-state</c>) as their frozen closed values so C# re-renders never clobber the live values
/// JS writes in the browser. There is no C# <c>@onclick</c> unless a consumer <c>OnClick</c> is
/// supplied, and even then it never opens/closes the overlay — opening is 0 round trips.
/// </summary>
public class BbPopoverTriggerFreezeTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbPopoverTriggerFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var manager = JSInterop.SetupModule(ManagerModulePath);
        manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<PopoverTriggerTestHost> Cut, PopoverContext Context) RenderPopover(
        Action? onClick = null, IReadOnlyDictionary<string, object>? triggerAttributes = null)
    {
        PopoverContext? context = null;
        var cut = RenderComponent<PopoverTriggerTestHost>(parameters => parameters
            .Add(p => p.OnClick, onClick is null ? default : EventCallback.Factory.Create<MouseEventArgs>(this, _ => onClick()))
            .Add(p => p.TriggerAttributes, triggerAttributes)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    [Fact]
    public void TriggerRendersDataBbTriggerPointingAtThePortalId()
    {
        var (cut, context) = RenderPopover();
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Equal(context.PortalId, trigger.GetAttribute("data-bb-trigger"));
    }

    [Fact]
    public void TriggerOpenStateAttributesAreFrozenClosedEvenWhenContextIsOpen()
    {
        var (cut, context) = RenderPopover();
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
        // The pointer-events:none open guard is gone (the toggle config closes on a trigger click).
        Assert.DoesNotContain("pointer-events", trigger.GetAttribute("style") ?? string.Empty);

        // Flip the C# open state (as the JS open notify would). The rendered attributes must NOT
        // change — JS owns them live in the browser; a changing C# value would clobber that.
        cut.InvokeAsync(() => context.Open());
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        trigger = cut.Find("button[data-bb-trigger]");
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
    }

    [Fact]
    public void TriggerHasNoServerSideClickHandlerByDefault()
    {
        var (cut, _) = RenderPopover();
        var trigger = cut.Find("button[data-bb-trigger]");

        // No OnClick → no Blazor handler at all; opening is delegated to the JS engine via
        // data-bb-trigger at 0 round trips. bUnit throws when dispatching an event the element has no
        // handler for — exactly the proof that no server-side handler exists.
        Assert.Throws<MissingEventHandlerException>(() => trigger.Click());
    }

    [Fact]
    public void ConsumerOnClickIsPreservedAsSideEffectOnlyAndNeverOpens()
    {
        var clicks = 0;
        var (cut, context) = RenderPopover(onClick: () => clicks++);
        var trigger = cut.Find("button[data-bb-trigger]");

        trigger.Click();

        // The side-effect handler forwards the callback but must NOT open the overlay (the engine
        // owns open/close), so there is no double-open.
        Assert.Equal(1, clicks);
        Assert.False(context.IsOpen);
    }

    [Fact]
    public void FrozenMarkersOverrideAConsumerSuppliedLiveAriaExpanded()
    {
        // Combobox/MultiSelect used to pass a live aria-expanded through the splat; the frozen marker
        // must win, otherwise a re-render would clobber the value JS owns.
        var (cut, _) = RenderPopover(triggerAttributes: new Dictionary<string, object>
        {
            ["aria-expanded"] = "true",
            ["role"] = "combobox"
        });
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        // A non-conflicting consumer attribute still passes through.
        Assert.Equal("combobox", trigger.GetAttribute("role"));
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class ContextProbe : ComponentBase
    {
        [CascadingParameter]
        public PopoverContext? Context { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class PopoverTriggerTestHost : ComponentBase
    {
        [Parameter]
        public EventCallback<MouseEventArgs> OnClick { get; set; }

        [Parameter]
        public IReadOnlyDictionary<string, object>? TriggerAttributes { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbPopover>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(popoverBuilder =>
            {
                popoverBuilder.OpenComponent<ContextProbe>(0);
                popoverBuilder.AddComponentParameter(1, "OnContext", OnContext);
                popoverBuilder.CloseComponent();

                popoverBuilder.OpenComponent<BbPopoverTrigger>(2);
                popoverBuilder.AddComponentParameter(3, "AsChild", false);
                popoverBuilder.AddComponentParameter(4, "OnClick", OnClick);
                if (TriggerAttributes != null)
                {
                    popoverBuilder.AddMultipleAttributes(5, TriggerAttributes);
                }
                popoverBuilder.AddComponentParameter(6, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "trigger")));
                popoverBuilder.CloseComponent();

                popoverBuilder.OpenComponent<BbPopoverContent>(7);
                popoverBuilder.AddComponentParameter(8, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "popover content")));
                popoverBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
