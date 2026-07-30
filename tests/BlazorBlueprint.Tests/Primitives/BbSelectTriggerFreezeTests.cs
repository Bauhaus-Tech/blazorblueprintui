using BlazorBlueprint.Primitives.Select;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// P1d freeze contract for the Select trigger and listbox (PLAN-JS-0-RTT.md P1d). The trigger is
/// JS-owned: it carries a <c>data-bb-trigger</c> marker (= the portal id) that the delegated
/// floating engine keys on, and it renders the open-state-varying attributes (<c>aria-expanded</c>,
/// <c>data-state</c>) as their frozen closed values so C# re-renders never clobber the live values
/// JS writes in the browser. The listbox <c>data-state</c> is frozen the same way. There is no
/// C# <c>@onclick</c>/<c>@onkeydown</c> on the trigger — opening the dropdown is 0 round trips.
/// </summary>
public class BbSelectTriggerFreezeTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbSelectTriggerFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var manager = JSInterop.SetupModule(ManagerModulePath);
        manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<SelectTriggerTestHost> Cut, SelectContext<string> Context) RenderSelect()
    {
        SelectContext<string>? context = null;
        var cut = RenderComponent<SelectTriggerTestHost>(parameters => parameters
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    [Fact]
    public void TriggerRendersDataBbTriggerPointingAtThePortalId()
    {
        var (cut, context) = RenderSelect();
        var expectedPortalId = $"select-portal-{context.ContentId}";

        var trigger = cut.Find("button[role='combobox']");

        Assert.Equal(expectedPortalId, trigger.GetAttribute("data-bb-trigger"));
        // The portal wrapper the delegated engine resolves shares that id.
        Assert.NotNull(cut.Find($"#{expectedPortalId}"));
    }

    [Fact]
    public void TriggerOpenStateAttributesAreFrozenClosedEvenWhenContextIsOpen()
    {
        var (cut, context) = RenderSelect();
        var trigger = cut.Find("button[role='combobox']");

        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));

        // Flip the C# open state (as the JS open notify would). The rendered attributes must NOT
        // change — JS owns them live in the browser; a changing C# value would clobber that.
        cut.InvokeAsync(() => context.Open());
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        trigger = cut.Find("button[role='combobox']");
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
    }

    [Fact]
    public void ListboxDataStateIsFrozenClosedEvenWhenContextIsOpen()
    {
        var (cut, context) = RenderSelect();

        cut.InvokeAsync(() => context.Open());
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        var listbox = cut.Find("[role='listbox']");
        Assert.Equal("closed", listbox.GetAttribute("data-state"));
        // The C#-rendered active-descendant tracking is gone; focus highlight is JS-owned.
        Assert.False(listbox.HasAttribute("aria-activedescendant"));
    }

    [Fact]
    public void TriggerHasNoServerSideClickHandler()
    {
        var (cut, _) = RenderSelect();
        var trigger = cut.Find("button[role='combobox']");

        // The trigger carries no C# @onclick/@onkeydown — opening is delegated to the JS engine via
        // data-bb-trigger, at 0 round trips. bUnit throws when asked to dispatch an event the
        // element has no handler for, which is exactly the proof that no server-side handler exists.
        Assert.Throws<MissingEventHandlerException>(() => trigger.Click());
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;
    }

    /// <summary>Captures the cascading SelectContext so tests can drive open/close directly.</summary>
    private sealed class ContextProbe : ComponentBase
    {
        [CascadingParameter]
        public SelectContext<string>? Context { get; set; }

        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class SelectTriggerTestHost : ComponentBase
    {
        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(selectBuilder =>
            {
                selectBuilder.OpenComponent<ContextProbe>(0);
                selectBuilder.AddComponentParameter(1, "OnContext", OnContext);
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectTrigger<string>>(2);
                selectBuilder.AddComponentParameter(3, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "trigger")));
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectContent<string>>(4);
                selectBuilder.AddComponentParameter(5, "ChildContent", (RenderFragment)(contentBuilder =>
                {
                    contentBuilder.OpenComponent<BbSelectItem<string>>(0);
                    contentBuilder.AddComponentParameter(1, "Value", "apple");
                    contentBuilder.AddComponentParameter(2, "ChildContent",
                        (RenderFragment)(b => b.AddContent(0, "Apple")));
                    contentBuilder.CloseComponent();
                }));
                selectBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
