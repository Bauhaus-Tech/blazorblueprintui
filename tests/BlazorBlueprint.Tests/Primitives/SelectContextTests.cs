using BlazorBlueprint.Primitives.Select;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

// Locks the ForceMount=true contract for Select: items are registered once when the
// content first mounts and stay registered across open/close. Opening must NOT drop them
// (the old ForceMount=false code cleared Items on open, relying on a re-mount to re-register
// — which never happens when the content is kept mounted).
public class SelectContextTests
{
    [Fact]
    public void OpenPreservesRegisteredItems()
    {
        var context = new SelectContext<string>();
        context.RegisterItem("apple", disabled: false, displayText: "Apple");

        // Sanity: the item resolves before any open.
        Assert.Equal("Apple", context.GetDisplayTextForValue("apple"));

        context.Open(new ElementReference("trigger-el"));

        // With ForceMount=true the item is still registered after opening.
        Assert.Equal("Apple", context.GetDisplayTextForValue("apple"));
    }

    [Fact]
    public void ReopenPreservesRegisteredItems()
    {
        var context = new SelectContext<string>();
        context.RegisterItem("banana", disabled: false, displayText: "Banana");

        context.Open(new ElementReference("trigger-el"));
        context.Close();
        context.Open(new ElementReference("trigger-el"));

        Assert.Equal("Banana", context.GetDisplayTextForValue("banana"));
    }
}
