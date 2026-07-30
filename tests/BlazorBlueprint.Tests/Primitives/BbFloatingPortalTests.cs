using System.Text.Json;
using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Floating;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// Freeze contract for BbFloatingPortal (PLAN-JS-0-RTT.md P1c). The C# open/position/visibility
/// lifecycle is gone: the wrapper renders once with a constant class, a frozen data-state="closed",
/// a style carrying only z-index, and the data-bb-floating config blob. Two bridges (C#→JS
/// openPortalById/closePortalById, JS→C# openChanged notify) keep state in sync without blocking
/// visuals. These bUnit tests assert the frozen DOM + the bridge calls; runtime positioning/behavior
/// is covered by the demo hosts + interop counter (see MANUAL_TEST.md), not jsdom.
/// </summary>
public class BbFloatingPortalTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbFloatingPortalTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddScoped<IPositioningService, PositioningService>();
        Services.AddLogging();
    }

    [Fact]
    public void WrapperCarriesPortalIdBbFloatingClassAndConfigBlob()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-under-test")
            .Add(x => x.IsOpen, false));

        cut.WaitForAssertion(() =>
        {
            var wrapper = cut.Find("[data-portal-content]");
            Assert.Equal("portal-under-test", wrapper.Id);
            Assert.Contains("bb-floating", wrapper.GetAttribute("class") ?? "");
            Assert.True(wrapper.HasAttribute("data-bb-floating"));
        }, WaitTimeout);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DataStateIsFrozenClosedRegardlessOfIsOpen(bool isOpen)
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, $"portal-frozen-{isOpen}")
            .Add(x => x.IsOpen, isOpen));

        cut.WaitForAssertion(() =>
        {
            var wrapper = cut.Find("[data-portal-content]");
            // The freeze: C# always renders data-state="closed"; JS flips it after mount.
            Assert.Equal("closed", wrapper.GetAttribute("data-state"));
        }, WaitTimeout);
    }

    [Fact]
    public void StyleCarriesOnlyZIndexNoCoordinatesOrVisibility()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-style")
            .Add(x => x.MatchAnchorWidth, true)
            .Add(x => x.IsOpen, true));

        cut.WaitForAssertion(() =>
        {
            var style = cut.Find("[data-portal-content]").GetAttribute("style") ?? "";
            Assert.Contains("z-index", style);
            Assert.DoesNotContain("top:", style);
            Assert.DoesNotContain("left:", style);
            Assert.DoesNotContain("visibility", style);
            Assert.DoesNotContain("opacity", style);
            Assert.DoesNotContain("width:", style);
            Assert.DoesNotContain("position:", style);
        }, WaitTimeout);
    }

    [Fact]
    public void ConfigBlobReflectsKindTriggerPositioningAndBehaviors()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-blob")
            .Add(x => x.ContentId, "content-blob")
            .Add(x => x.TriggerId, "trigger-blob")
            .Add(x => x.MatchAnchorWidth, true)
            .Add(x => x.Offset, 12)
            .Add(x => x.Config, new FloatingConfig
            {
                Kind = "select",
                Trigger = "toggle",
                SingleOpenGroup = "select",
                ClickOutside = true,
                SelectKeyboard = true,
            })
            .Add(x => x.IsOpen, false));

        JsonElement blob = default;
        cut.WaitForAssertion(() =>
        {
            var raw = cut.Find("[data-portal-content]").GetAttribute("data-bb-floating");
            blob = JsonDocument.Parse(raw!).RootElement;
        }, WaitTimeout);

        Assert.Equal("portal-blob", blob.GetProperty("portalId").GetString());
        Assert.Equal("trigger-blob", blob.GetProperty("triggerId").GetString());
        Assert.Equal("content-blob", blob.GetProperty("contentId").GetString());
        Assert.Equal("select", blob.GetProperty("kind").GetString());
        Assert.Equal("toggle", blob.GetProperty("trigger").GetString());
        Assert.Equal("select", blob.GetProperty("singleOpenGroup").GetString());

        var positioning = blob.GetProperty("positioning");
        Assert.Equal(12, positioning.GetProperty("offset").GetInt32());
        Assert.True(positioning.GetProperty("matchReferenceWidth").GetBoolean());

        var behaviors = blob.GetProperty("behaviors");
        Assert.True(behaviors.GetProperty("clickOutside").GetBoolean());
        Assert.True(behaviors.GetProperty("selectKeyboard").GetBoolean());
        Assert.False(behaviors.GetProperty("menuKeyboard").GetBoolean());
    }

    [Fact]
    public void PlacementBlobComposesSideAndAlign()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-placement")
            .Add(x => x.Side, PopoverSide.Top)
            .Add(x => x.Align, PopoverAlign.Start)
            .Add(x => x.IsOpen, false));

        cut.WaitForAssertion(() =>
        {
            var raw = cut.Find("[data-portal-content]").GetAttribute("data-bb-floating");
            var placement = JsonDocument.Parse(raw!).RootElement
                .GetProperty("positioning").GetProperty("placement").GetString();
            Assert.Equal("top-start", placement);
        }, WaitTimeout);
    }

    [Fact]
    public void FlipDefaultsTrueAndSerializesFalseWhenPinned()
    {
        // Default: flip enabled (auto up/down) — omitted-or-true keeps today's behavior.
        var auto = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-flip-auto")
            .Add(x => x.IsOpen, false));
        auto.WaitForAssertion(() =>
        {
            var raw = auto.Find("#portal-flip-auto").GetAttribute("data-bb-floating");
            Assert.True(JsonDocument.Parse(raw!).RootElement.GetProperty("positioning").GetProperty("flip").GetBoolean());
        }, WaitTimeout);

        // Flip=false pins the surface to Side so it can't flip off-screen (the bottom-only fix).
        var pinned = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-flip-pinned")
            .Add(x => x.Flip, false)
            .Add(x => x.IsOpen, false));
        pinned.WaitForAssertion(() =>
        {
            var raw = pinned.Find("#portal-flip-pinned").GetAttribute("data-bb-floating");
            Assert.False(JsonDocument.Parse(raw!).RootElement.GetProperty("positioning").GetProperty("flip").GetBoolean());
        }, WaitTimeout);
    }

    [Theory]
    [InlineData(FloatingFlipBehavior.Auto, PopoverSide.Bottom, true)]
    [InlineData(FloatingFlipBehavior.BottomOnly, PopoverSide.Bottom, false)]
    [InlineData(FloatingFlipBehavior.TopOnly, PopoverSide.Top, false)]
    public void FlipBehaviorResolvesToSideAndFlip(FloatingFlipBehavior behavior, PopoverSide expectedSide, bool expectedFlip)
    {
        var (side, flip) = behavior.Resolve();
        Assert.Equal(expectedSide, side);
        Assert.Equal(expectedFlip, flip);
    }

    [Fact]
    public void OpeningDrivesOpenPortalByIdBridge()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-open")
            .Add(x => x.IsOpen, false));

        cut.SetParametersAndRender(p => p.Add(x => x.IsOpen, true));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == "portal-open"),
            WaitTimeout);
    }

    [Fact]
    public void ClosingDrivesClosePortalByIdWithProgrammaticReason()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-close")
            .Add(x => x.IsOpen, true));

        cut.SetParametersAndRender(p => p.Add(x => x.IsOpen, false));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "closePortalById"
                    && (string)i.Arguments[0]! == "portal-close"
                    && (string)i.Arguments[1]! == "programmatic"),
            WaitTimeout);
    }

    [Fact]
    public void ClosingWithRestoreFocusPassesRestoreReason()
    {
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-close-restore")
            .Add(x => x.RestoreFocusOnClose, true)
            .Add(x => x.IsOpen, true));

        cut.SetParametersAndRender(p => p.Add(x => x.IsOpen, false));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "closePortalById"
                    && (string)i.Arguments[0]! == "portal-close-restore"
                    && (string)i.Arguments[1]! == "restore"),
            WaitTimeout);
    }

    [Fact]
    public void NotifyOpenChangedRaisesIsOpenChangedAndEchoGuardSuppressesReBridge()
    {
        var openChanges = new List<bool>();
        // The host syncs IsOpen from IsOpenChanged, exactly as a real owner does (Context.Close()).
        // Without that sync the echo-guard branch (IsOpen == _jsOpenState) is never reached.
        var cut = RenderComponent<PortalTestHost>(p => p
            .Add(x => x.PortalId, "portal-notify")
            .Add(x => x.IsOpen, true)
            .Add(x => x.OnOpenChanged, openChanges.Add));

        // Let the open bridge settle so the initial openPortalById is behind us.
        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations, i => i.Identifier == "openPortalById"),
            WaitTimeout);
        var invocationsAfterOpen = _manager.Invocations.Count;

        // Simulate a JS-initiated close notify (e.g. click-outside).
        cut.InvokeAsync(() => _notifications.FireNotify("portal-notify", "openChanged", "false"));

        cut.WaitForAssertion(() => Assert.Contains(false, openChanges), WaitTimeout);

        // Echo-guard proof: the notify already set _jsOpenState=false before IsOpenChanged flipped
        // the host's IsOpen to false, so the resulting render must drive NEITHER a closePortalById
        // (no echo back to JS) NOR a spurious openPortalById (no reopen loop, A2).
        var afterNotify = _manager.Invocations.Skip(invocationsAfterOpen).ToList();
        Assert.DoesNotContain(afterNotify, i => i.Identifier == "closePortalById");
        Assert.DoesNotContain(afterNotify, i => i.Identifier == "openPortalById");
    }

    [Fact]
    public void MissingPortalIdThrows()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            RenderComponent<PortalTestHost>(p => p
                .Add(x => x.PortalId, "")
                .Add(x => x.IsOpen, false)));

        Assert.Contains("PortalId", ex.Message);
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;

        public void FireNotify(string portalId, string kind, string? payload)
        {
            if (_handlers.TryGetValue(portalId, out var handler))
            {
                handler(kind, payload);
            }
        }
    }

    private sealed class PortalTestHost : ComponentBase
    {
        [Parameter] public bool IsOpen { get; set; }
        [Parameter] public string PortalId { get; set; } = "test-portal";
        [Parameter] public bool MatchAnchorWidth { get; set; }
        [Parameter] public int Offset { get; set; } = 4;
        [Parameter] public PopoverSide Side { get; set; } = PopoverSide.Bottom;
        [Parameter] public PopoverAlign Align { get; set; } = PopoverAlign.Center;
        [Parameter] public string? ContentId { get; set; }
        [Parameter] public string? TriggerId { get; set; }
        [Parameter] public bool RestoreFocusOnClose { get; set; }
        [Parameter] public bool Flip { get; set; } = true;
        [Parameter] public FloatingConfig? Config { get; set; }
        [Parameter] public EventCallback<bool> OnOpenChanged { get; set; }

        // Mirrors a real owner: IsOpen is driven both by the parameter (programmatic open/close)
        // and by the portal's IsOpenChanged notify (JS-initiated close), so the echo-guard sees a
        // convergent state instead of a permanently-stale IsOpen.
        private bool _isOpen;

        protected override void OnParametersSet() => _isOpen = IsOpen;

        private void HandlePortalOpenChanged(bool open)
        {
            _isOpen = open;
            OnOpenChanged.InvokeAsync(open);
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbFloatingPortal>(1);
            builder.AddComponentParameter(2, "PortalId", PortalId);
            builder.AddComponentParameter(3, "IsOpen", _isOpen);
            builder.AddComponentParameter(4, "IsOpenChanged", EventCallback.Factory.Create<bool>(this, HandlePortalOpenChanged));
            builder.AddComponentParameter(5, "Config", Config);
            builder.AddComponentParameter(6, "RestoreFocusOnClose", RestoreFocusOnClose);
            builder.AddComponentParameter(7, "TriggerId", TriggerId);
            builder.AddComponentParameter(8, "ContentId", ContentId);
            builder.AddComponentParameter(9, "MatchAnchorWidth", MatchAnchorWidth);
            builder.AddComponentParameter(10, "Offset", Offset);
            builder.AddComponentParameter(11, "Side", Side);
            builder.AddComponentParameter(12, "Align", Align);
            builder.AddComponentParameter(13, "Flip", Flip);
            builder.AddComponentParameter(14, "ChildContent", (RenderFragment)(b => b.AddContent(0, "portal content")));
            builder.CloseComponent();
        }
    }
}
