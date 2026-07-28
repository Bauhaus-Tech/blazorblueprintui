using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

/// <summary>
/// The user-facing half of the static-rendering contract: it is not enough for the floating
/// wrapper to reach the prerendered HTML, the options have to be in it too. A wrapper with an
/// empty listbox still leaves the user clicking a dropdown that shows nothing until the circuit
/// attaches.
/// </summary>
public class BbSelectStaticRenderingTests
{
    [Fact]
    public async Task SelectOptionsAreRenderedDuringStaticServerRendering()
    {
        var html = await RenderStaticAsync<SelectHost>();

        Assert.Contains("role=\"listbox\"", html, StringComparison.Ordinal);
        Assert.Contains("Option One", html, StringComparison.Ordinal);
        Assert.Contains("Option Two", html, StringComparison.Ordinal);
        Assert.Contains("Option Three", html, StringComparison.Ordinal);
        Assert.Equal(3, CountOccurrences(html, "role=\"option\""));
    }

    [Fact]
    public async Task OptionsLoadedAsynchronouslyStillReachTheStaticOutput()
    {
        // The realistic shape: a page renders once with nothing loaded, awaits its data, then
        // re-renders with the real options. The portal content has to follow that second render.
        // If the host drops the refresh, the prerendered listbox is stuck on the empty first pass —
        // a dropdown that exists in the HTML but has nothing in it.
        var html = await RenderStaticAsync<AsyncOptionsHost>();

        Assert.Contains("Loaded One", html, StringComparison.Ordinal);
        Assert.Contains("Loaded Two", html, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(html, "role=\"option\""));
    }

    [Fact]
    public async Task MultiSelectOptionsAreRenderedDuringStaticServerRendering()
    {
        var html = await RenderStaticAsync<MultiSelectHost>();

        Assert.Contains("Alpha", html, StringComparison.Ordinal);
        Assert.Contains("Beta", html, StringComparison.Ordinal);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = haystack.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
        }

        return count;
    }

    private static async Task<string> RenderStaticAsync<THost>()
        where THost : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBlazorBlueprintComponents();
        services.AddScoped<IJSRuntime, NoopJSRuntime>();

        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<THost>();
            return output.ToHtmlString();
        });
    }

    private sealed class NoopJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);
    }

    private sealed class SelectHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<int>>(1);
            builder.AddComponentParameter(2, "Options", (IEnumerable<SelectOption<int>>)new[]
            {
                new SelectOption<int>(1, "Option One"),
                new SelectOption<int>(2, "Option Two"),
                new SelectOption<int>(3, "Option Three"),
            });
            builder.AddComponentParameter(3, "Placeholder", "Choose");
            builder.CloseComponent();
        }
    }

    private sealed class AsyncOptionsHost : ComponentBase
    {
        private IEnumerable<SelectOption<int>> _options = [];

        protected override async Task OnInitializedAsync()
        {
            await Task.Delay(20);
            _options =
            [
                new SelectOption<int>(1, "Loaded One"),
                new SelectOption<int>(2, "Loaded Two"),
            ];
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<int>>(1);
            builder.AddComponentParameter(2, "Options", _options);
            builder.AddComponentParameter(3, "Placeholder", "Choose");
            builder.CloseComponent();
        }
    }

    private sealed class MultiSelectHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbMultiSelect<string>>(1);
            builder.AddComponentParameter(2, "Options", (IEnumerable<SelectOption<string>>)new[]
            {
                new SelectOption<string>("a", "Alpha"),
                new SelectOption<string>("b", "Beta"),
            });
            builder.CloseComponent();
        }
    }
}
