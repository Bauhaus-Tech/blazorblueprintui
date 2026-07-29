using System.Text.Json;
using BlazorBlueprint.Primitives.Select;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// Select under the frozen portal (PLAN-JS-0-RTT.md P1c). Click-outside + select-keyboard are
/// declared in the config blob and wired JS-side; open/close flows through the bridge. Focus
/// restore is JS-owned: an intentional close (restoreFocus:true) reaches JS as a "restore" close
/// reason, a plain close as "programmatic". The old FloatingService.OpenAsync request path is gone.
/// </summary>
public class BbSelectContentTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbSelectContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<SelectTestHost> Cut, SelectContext<string> Context) RenderSelect(string? defaultValue = null)
    {
        SelectContext<string>? context = null;
        var cut = RenderComponent<SelectTestHost>(parameters => parameters
            .Add(p => p.DefaultValue, defaultValue)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private static JsonElement Blob(IRenderedComponent<SelectTestHost> cut, TimeSpan timeout)
    {
        JsonElement blob = default;
        cut.WaitForAssertion(() =>
        {
            var raw = cut.Find("[data-bb-floating]").GetAttribute("data-bb-floating");
            blob = JsonDocument.Parse(raw!).RootElement;
        }, timeout);
        return blob;
    }

    [Fact]
    public void BlobDeclaresSelectKindToggleSingleOpenAndBehaviors()
    {
        var (cut, context) = RenderSelect(defaultValue: "banana");

        var blob = Blob(cut, WaitTimeout);
        Assert.Equal("select", blob.GetProperty("kind").GetString());
        Assert.Equal("toggle", blob.GetProperty("trigger").GetString());
        Assert.Equal("select", blob.GetProperty("singleOpenGroup").GetString());
        Assert.Equal(context.TriggerId, blob.GetProperty("triggerId").GetString());

        var behaviors = blob.GetProperty("behaviors");
        Assert.True(behaviors.GetProperty("clickOutside").GetBoolean());
        Assert.True(behaviors.GetProperty("selectKeyboard").GetBoolean());
        Assert.False(behaviors.GetProperty("menuKeyboard").GetBoolean());
    }

    [Fact]
    public void OpenDrivesOpenPortalByIdBridge()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";

        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId),
            WaitTimeout);
    }

    [Fact]
    public void IntentionalCloseDrivesRestoreCloseReason()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        cut.InvokeAsync(() => context.Close(restoreFocus: true));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "closePortalById"
                    && (string)i.Arguments[0]! == portalId
                    && (string)i.Arguments[1]! == "restore"),
            WaitTimeout);
    }

    [Fact]
    public void PlainCloseDrivesProgrammaticCloseReason()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        cut.InvokeAsync(() => context.Close());

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "closePortalById"
                    && (string)i.Arguments[0]! == portalId
                    && (string)i.Arguments[1]! == "programmatic"),
            WaitTimeout);
    }

    [Fact]
    public void JsOpenNotifySyncsContextOpenWithoutReBridging()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";

        // P1d: the JS-owned trigger opens the portal locally and notifies. C# must mirror the open
        // into the context (so the portal's IsOpen matches what JS reflects) WITHOUT firing a
        // redundant openPortalById — the echo-guard preventing a reopen loop. This is the core new
        // path in P1d; the close direction is covered by JsCloseNotifySyncsContextClosed.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "true"));

        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);
        Assert.DoesNotContain(_manager.Invocations,
            i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId);
    }

    [Fact]
    public void JsCloseNotifySyncsContextClosed()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "false"));

        cut.WaitForAssertion(() => Assert.False(context.IsOpen), WaitTimeout);
    }

    [Fact]
    public void NoComponentInitiatedSelectOrClickOutsideImport()
    {
        var (cut, context) = RenderSelect();
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        var portalId = $"select-portal-{context.ContentId}";
        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations, i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId),
            WaitTimeout);

        // Keyboard/click-outside are wired JS-side from the blob; C# imports none of their modules.
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "select.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "focusInitialOption");
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "setupKeyboardNavigation");
    }

    private static bool InvokesModule(JSRuntimeInvocation invocation, string moduleFileName)
        => invocation.Identifier == "import"
            && invocation.Arguments.Count > 0
            && (invocation.Arguments[0] as string ?? string.Empty).Contains(moduleFileName, StringComparison.Ordinal);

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

    private sealed class SelectTestHost : ComponentBase
    {
        [Parameter]
        public string? DefaultValue { get; set; }

        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "DefaultValue", DefaultValue);
            builder.AddComponentParameter(3, "ChildContent", (RenderFragment)(selectBuilder =>
            {
                selectBuilder.OpenComponent<ContextProbe>(0);
                selectBuilder.AddComponentParameter(1, "OnContext", OnContext);
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectContent<string>>(2);
                selectBuilder.AddComponentParameter(3, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "select content")));
                selectBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
