using BlazorBlueprint.Primitives.Extensions;
using BlazorBlueprint.Primitives.Popover;
using BlazorBlueprint.Primitives.Select;
using BlazorBlueprint.Primitives.Services;
using BlazorBlueprint.Primitives.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// Ids have to survive the handover from the prerendered page to the circuit that replaces it.
///
/// They cross that boundary: a surface opened before the circuit connects reports its result keyed
/// on the id it was rendered with, and the interactive pass can only act on that report if it
/// arrives at the same id. When they differ the report is dropped silently — no error, no log, the
/// user's choice simply does not stick.
///
/// Two independent service scopes are exactly what the framework gives the two passes, so rendering
/// the same tree in each is a faithful reproduction.
/// </summary>
public class ComponentIdStabilityTests
{
    [Fact]
    public async Task TheSameTreeRendersTheSameIdsInTwoIndependentScopes()
    {
        var first = await RenderAsync();
        var second = await RenderAsync();

        Assert.NotEmpty(first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ProviderCountsPerPrefixFromZeroInEachScope()
    {
        var scopeOne = new ComponentIdProvider();
        var scopeTwo = new ComponentIdProvider();

        Assert.Equal("popover-1", scopeOne.NextId("popover"));
        Assert.Equal("popover-2", scopeOne.NextId("popover"));
        Assert.Equal("select-1", scopeOne.NextId("select"));

        // A fresh scope repeats the sequence — that is what makes the two passes agree.
        Assert.Equal("popover-1", scopeTwo.NextId("popover"));
    }

    private static async Task<List<string>> RenderAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBlazorBlueprintPrimitives();
        services.AddScoped<IJSRuntime, NoopJSRuntime>();

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await using var renderer = new HtmlRenderer(scope.ServiceProvider, provider.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<IdHost>();
            return output.ToHtmlString();
        });

        return System.Text.RegularExpressions.Regex.Matches(html, "id=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToList();
    }

    private sealed class NoopJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromResult<TValue>(default!);
    }

    private sealed class IdHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbPopover>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(popover =>
            {
                popover.OpenComponent<BbPopoverContent>(0);
                popover.AddComponentParameter(1, "ChildContent", (RenderFragment)(c => c.AddContent(0, "content")));
                popover.CloseComponent();
            }));
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<int>>(3);
            builder.AddComponentParameter(4, "ChildContent", (RenderFragment)(select =>
            {
                select.OpenComponent<BbSelectContent<int>>(0);
                select.AddComponentParameter(1, "ChildContent", (RenderFragment)(content =>
                {
                    content.OpenComponent<BbSelectItem<int>>(0);
                    content.AddComponentParameter(1, "Value", 1);
                    content.AddComponentParameter(2, "Text", "One");
                    content.CloseComponent();

                    content.OpenComponent<BbSelectItem<int>>(3);
                    content.AddComponentParameter(4, "Value", 2);
                    content.AddComponentParameter(5, "Text", "Two");
                    content.CloseComponent();
                }));
                select.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
