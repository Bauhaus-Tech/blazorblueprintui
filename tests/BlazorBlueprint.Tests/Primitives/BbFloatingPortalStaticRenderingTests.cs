using BlazorBlueprint.Primitives.Floating;
using BlazorBlueprint.Primitives.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// Static server-side rendering contract for BbFloatingPortal.
///
/// bUnit cannot express this: it always runs the full client lifecycle, including OnAfterRender.
/// Static SSR never calls OnAfterRender — there is no DOM to have rendered into — so a portal that
/// only registers itself there produces markup with a trigger but no floating surface, no config
/// blob and no options. On a real circuit that leaves every dropdown inert until the circuit
/// attaches and re-renders, which on a remote link is seconds.
///
/// <see cref="HtmlRenderer"/> gives exactly the static-SSR semantics the framework uses for
/// prerendering, so these tests pin the contract where it actually matters.
/// </summary>
public class BbFloatingPortalStaticRenderingTests
{
    [Fact]
    public async Task PortalContentIsRenderedDuringStaticServerRendering()
    {
        var html = await RenderStaticAsync(parameters: new Dictionary<string, object?>
        {
            ["PortalId"] = "ssr-portal",
            ["ContentId"] = "ssr-content",
            ["TriggerId"] = "ssr-trigger"
        });

        Assert.Contains("data-portal-content", html, StringComparison.Ordinal);
        Assert.Contains("id=\"ssr-portal\"", html, StringComparison.Ordinal);
        Assert.Contains("portal content", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfigBlobIsRenderedDuringStaticServerRendering()
    {
        var html = await RenderStaticAsync(parameters: new Dictionary<string, object?>
        {
            ["PortalId"] = "ssr-blob-portal",
            ["ContentId"] = "ssr-blob-content",
            ["TriggerId"] = "ssr-blob-trigger"
        });

        // Without the blob the JS engine resolves no config for the trigger and the click is a no-op,
        // so shipping the wrapper without it would be pointless.
        Assert.Contains("data-bb-floating", html, StringComparison.Ordinal);
        Assert.Contains("ssr-blob-trigger", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaticRenderingFreezesTheWrapperClosed()
    {
        var html = await RenderStaticAsync(parameters: new Dictionary<string, object?>
        {
            ["PortalId"] = "ssr-frozen",
            ["IsOpen"] = true
        });

        // The freeze must survive into the prerendered markup: JS owns data-state after mount, and
        // CSS keyed on the closed baseline is what keeps the options invisible before the engine runs.
        Assert.Contains("data-state=\"closed\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NestedPortalsBothRenderWithoutLoopingTheHost()
    {
        // A portal registering while the host is rendering another portal's content is the case the
        // host's re-entrancy guard exists for (a Combobox inside a Dialog). Registration must still
        // be picked up — it is a structural change — but it must converge rather than re-render
        // forever. A hang here is the failure mode; the test completing is the assertion.
        var html = await RenderStaticAsync<NestedPortalHost>(new Dictionary<string, object?>());

        Assert.Contains("id=\"outer-portal\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"inner-portal\"", html, StringComparison.Ordinal);
        Assert.Contains("inner content", html, StringComparison.Ordinal);
    }

    private static Task<string> RenderStaticAsync(Dictionary<string, object?> parameters) =>
        RenderStaticAsync<StaticPortalHost>(parameters);

    private static async Task<string> RenderStaticAsync<THost>(Dictionary<string, object?> parameters)
        where THost : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IPortalService, PortalService>();
        services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        services.AddScoped<IFloatingNotificationService, NoopNotificationService>();
        services.AddScoped<IPositioningService, PositioningService>();
        services.AddScoped<IJSRuntime, NoopJSRuntime>();

        await using var provider = services.BuildServiceProvider();
        var loggerFactory = provider.GetRequiredService<ILoggerFactory>();

        await using var renderer = new HtmlRenderer(provider, loggerFactory);

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<THost>(
                ParameterView.FromDictionary(parameters));
            return output.ToHtmlString();
        });
    }

    private sealed class NoopNotificationService : IFloatingNotificationService
    {
        public void Register(string portalId, Action<string, string?> handler)
        {
        }

        public void Unregister(string portalId)
        {
        }

        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class NoopJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);
    }

    private sealed class StaticPortalHost : ComponentBase
    {
        [Parameter] public string PortalId { get; set; } = "static-portal";
        [Parameter] public string? ContentId { get; set; }
        [Parameter] public string? TriggerId { get; set; }
        [Parameter] public bool IsOpen { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            // Host first, content after — the layout ordering HolmyWeb actually uses.
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbFloatingPortal>(1);
            builder.AddComponentParameter(2, "PortalId", PortalId);
            builder.AddComponentParameter(3, "ContentId", ContentId);
            builder.AddComponentParameter(4, "TriggerId", TriggerId);
            builder.AddComponentParameter(5, "IsOpen", IsOpen);
            builder.AddComponentParameter(6, "ChildContent", (RenderFragment)(b => b.AddContent(0, "portal content")));
            builder.CloseComponent();
        }
    }

    private sealed class NestedPortalHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbFloatingPortal>(1);
            builder.AddComponentParameter(2, "PortalId", "outer-portal");
            builder.AddComponentParameter(3, "ChildContent", (RenderFragment)(outer =>
            {
                outer.AddContent(0, "outer content");
                outer.OpenComponent<BbFloatingPortal>(1);
                outer.AddComponentParameter(2, "PortalId", "inner-portal");
                outer.AddComponentParameter(3, "ChildContent", (RenderFragment)(inner => inner.AddContent(0, "inner content")));
                outer.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
