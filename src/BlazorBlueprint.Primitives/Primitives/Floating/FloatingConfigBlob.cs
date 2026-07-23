using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlazorBlueprint.Primitives.Floating;

// Serialization DTOs for the data-bb-floating blob (PLAN-JS-0-RTT.md §2.1). Kept separate from
// the public FloatingConfig so the wire shape (camelCase, nested positioning/behaviors) matches
// what floating-config.js parses, without leaking JSON concerns into the public record.
// Serialized once per instance via the source-gen context below (no reflection at runtime).

internal sealed class FloatingConfigBlob
{
    public string PortalId { get; init; } = "";
    public string? TriggerId { get; init; }
    public string? ContentId { get; init; }
    public string Kind { get; init; } = "popover";
    public string Trigger { get; init; } = "toggle";
    public string? SingleOpenGroup { get; init; }
    public string Filter { get; init; } = "none";
    public bool CloseOnSelect { get; init; } = true;
    public bool RestoreFocusOnSelect { get; init; } = true;
    public bool MenuLoop { get; init; } = true;
    public int ShowDelay { get; init; }
    public int HideDelay { get; init; }
    public FloatingPositioningBlob Positioning { get; init; } = new();
    public FloatingBehaviorsBlob Behaviors { get; init; } = new();
}

internal sealed class FloatingPositioningBlob
{
    public string Placement { get; init; } = "bottom";
    public int Offset { get; init; } = 4;
    public string Strategy { get; init; } = "absolute";
    public bool MatchReferenceWidth { get; init; }
    // Whether the flip middleware may move the surface to the opposite side when the preferred side
    // lacks space. Default true (auto up/down). false pins it to Placement so it can't flip off-screen.
    public bool Flip { get; init; } = true;
}

internal sealed class FloatingBehaviorsBlob
{
    public bool ClickOutside { get; init; }
    public bool SelectKeyboard { get; init; }
    public bool MenuKeyboard { get; init; }
    public bool Escape { get; init; }
    public string? FocusSelector { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FloatingConfigBlob))]
internal sealed partial class FloatingConfigJsonContext : JsonSerializerContext
{
}
