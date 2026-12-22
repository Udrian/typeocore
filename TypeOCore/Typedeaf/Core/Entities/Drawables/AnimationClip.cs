using System.Text.Json;
using System.Text.Json.Serialization;
using TypeOEngine.Typedeaf.Core.Common;

namespace TypeOEngine.Typedeaf.Core.Entities.Drawables;

/// <summary>Serializable frame-based animation data. Later layers override or blend with earlier layers.</summary>
public sealed class AnimationClip
{
    /// <summary>Gets or sets the inclusive last frame.</summary>
    public int EndFrame { get; set; } = 240;
    /// <summary>Gets or sets the playback rate.</summary>
    public int FramesPerSecond { get; set; } = 24;
    /// <summary>Gets or sets whether playback wraps after the last frame.</summary>
    public bool Loop { get; set; }
    /// <summary>Gets or sets the animation layers.</summary>
    public List<AnimationLayer> Layers { get; set; } = new();

    /// <summary>Enables exactly one layer while preserving its targets, poses and other settings.</summary>
    public void SetActiveLayer(int index)
    {
        if (Layers == null || index < 0 || index >= Layers.Count)
            throw new ArgumentOutOfRangeException(nameof(index), "Select a layer belonging to this animation.");
        Validate();
        for (var layer = 0; layer < Layers.Count; layer++)
            Layers[layer].Disabled = layer != index;
    }

    /// <summary>Gets the serialization options shared by pose recording and playback.</summary>
    public static JsonSerializerOptions SerializationOptions { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions { IgnoreReadOnlyProperties = true };
        options.Converters.Add(new AnimationColorConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>Validates frame limits, target identifiers, and marker uniqueness.</summary>
    public void Validate()
    {
        MigrateLegacyLayers();
        if (EndFrame < 1 || EndFrame > 36000 || FramesPerSecond < 1 || FramesPerSecond > 240)
            throw new InvalidOperationException("Animation requires an end frame from 1 to 36000 and FPS from 1 to 240.");
        if (Layers == null || Layers.Any(layer => layer == null))
            throw new InvalidOperationException("Animation layers cannot be null.");
        foreach (var layer in Layers)
        {
            if (!double.IsFinite(layer.Weight) || layer.Weight < 0 || layer.Weight > 1)
                throw new InvalidOperationException($"Layer '{layer.Name}' requires a blend weight from 0 to 1.");
            if (layer.Targets == null || layer.Targets.Any(target => target == null || string.IsNullOrWhiteSpace(target.TargetId)
                    || target.Properties == null || target.Properties.Any(string.IsNullOrWhiteSpace)
                    || target.Properties.Distinct(StringComparer.Ordinal).Count() != target.Properties.Count)
                || layer.Targets.Select(target => target.TargetId).Distinct(StringComparer.Ordinal).Count() != layer.Targets.Count)
                throw new InvalidOperationException($"Layer '{layer.Name}' requires unique targets and property names.");
            if (layer.Keyframes == null || layer.Keyframes.Any(key => key == null || key.Frame < 0
                    || key.Frame > EndFrame || key.Values == null || key.TargetValues == null
                    || key.TargetValues.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value == null))
                || layer.Keyframes.Select(key => key.Frame).Distinct().Count() != layer.Keyframes.Count)
                throw new InvalidOperationException($"Layer '{layer.Name}' has invalid or duplicate keyframes.");
            if (layer.Events == null || layer.Events.Any(marker => marker == null || marker.Frame < 0
                    || marker.Frame > EndFrame || string.IsNullOrWhiteSpace(marker.Name))
                || layer.Events.Select(marker => marker.Frame).Distinct().Count() != layer.Events.Count)
                throw new InvalidOperationException($"Layer '{layer.Name}' has invalid or duplicate event markers.");
        }
    }

    private void MigrateLegacyLayers()
    {
        if (Layers == null) return;
        foreach (var layer in Layers)
        {
            if (layer == null || string.IsNullOrWhiteSpace(layer.TargetId) || layer.Targets == null || layer.Targets.Count != 0
                || layer.Keyframes == null || layer.Keyframes.Any(key => key?.Values == null || key.TargetValues == null))
                continue;
            var names = layer.Keyframes.SelectMany(key => key.Values.Keys)
                .Where(name => name != nameof(Drawable.DrawOrder)).Distinct(StringComparer.Ordinal).ToList();
            layer.Targets.Add(new AnimationLayerTarget { TargetId = layer.TargetId, Properties = names });
            foreach (var key in layer.Keyframes)
                key.TargetValues[layer.TargetId] = new Dictionary<string, JsonElement>(key.Values, StringComparer.Ordinal);
        }
    }

    /// <summary>Returns an independent copy suitable for editor undo and property overrides.</summary>
    public AnimationClip Copy() => FromJson(ToJson());
    /// <summary>Enumerates enabled layer events at a frame, in layer order.</summary>
    public IEnumerable<AnimationEvent> EventsAt(int frame, Func<AnimationLayer, bool> includeLayer = null) =>
        Layers.Where(layer => includeLayer?.Invoke(layer) ?? !layer.Disabled)
            .SelectMany(layer => layer.Events.Where(marker => marker.Frame == frame));

    /// <summary>Enumerates events crossed in forward playback order, including each loop.</summary>
    public IEnumerable<AnimationEvent> EventsCrossed(double from, double distance, bool loop,
        Func<AnimationLayer, bool> includeLayer = null)
    {
        if (!double.IsFinite(from) || from < 0 || from > EndFrame + 1 ||
            !double.IsFinite(distance) || distance < 0 || !double.IsFinite(from + distance))
            throw new ArgumentOutOfRangeException(nameof(distance));
        var events = Layers.Where(layer => includeLayer?.Invoke(layer) ?? !layer.Disabled)
            .SelectMany((layer, index) => layer.Events.Select(marker => (marker, index)))
            .OrderBy(item => item.marker.Frame).ThenBy(item => item.index).ToArray();
        if (events.Length == 0 || distance == 0) yield break;
        var end = loop ? from + distance : Math.Min(EndFrame, from + distance);
        var period = (double)EndFrame + 1;
        var cycle = 0d;
        while (cycle <= end)
        {
            foreach (var item in events)
            {
                var position = cycle + item.marker.Frame;
                if (position > from && position <= end)
                    yield return item.marker;
            }
            if (!loop) yield break;
            var next = cycle + period;
            if (next <= cycle)
                throw new InvalidOperationException("The playback interval is too large to represent.");
            cycle = next;
        }
    }

    /// <summary>Serializes this clip and its pose values.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SerializationOptions);
    /// <summary>Loads and validates serialized animation data.</summary>
    public static AnimationClip FromJson(string json)
    {
        var clip = JsonSerializer.Deserialize<AnimationClip>(json, SerializationOptions)
            ?? throw new JsonException("Animation data cannot be null.");
        clip.Validate();
        return clip;
    }

    private sealed class AnimationColorConverter : JsonConverter<Color>
    {
        public override Color Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var value = JsonDocument.ParseValue(ref reader);
            var root = value.RootElement;
            return new Color(root.GetProperty("A").GetByte(), root.GetProperty("R").GetByte(),
                root.GetProperty("G").GetByte(), root.GetProperty("B").GetByte());
        }

        public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("A", value.A);
            writer.WriteNumber("R", value.R);
            writer.WriteNumber("G", value.G);
            writer.WriteNumber("B", value.B);
            writer.WriteEndObject();
        }
    }
}

/// <summary>A group of child properties recorded together at each layer keyframe.</summary>
public sealed class AnimationLayer
{
    /// <summary>Gets or sets the layer display name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Gets or sets whether this layer's animation contribution is disabled.</summary>
    public bool Disabled { get; set; }
    /// <summary>Gets or sets the legacy single-child identifier.</summary>
    public string TargetId { get; set; } = "";
    /// <summary>Gets or sets the direct children and properties included in this layer.</summary>
    public List<AnimationLayerTarget> Targets { get; set; } = new();
    /// <summary>Gets or sets whether this layer blends with the result of earlier layers.</summary>
    public bool Blend { get; set; }
    /// <summary>Gets or sets the blend weight from zero to one.</summary>
    public double Weight { get; set; } = 0.5;
    /// <summary>Gets or sets the recorded poses.</summary>
    public List<AnimationKeyframe> Keyframes { get; set; } = new();
    /// <summary>Gets or sets the named events emitted at frames in this layer.</summary>
    public List<AnimationEvent> Events { get; set; } = new();
}

/// <summary>A named component event emitted at a whole-frame position.</summary>
public sealed class AnimationEvent
{
    /// <summary>Gets or sets the frame at which this event is emitted.</summary>
    public int Frame { get; set; }
    /// <summary>Gets or sets the component event signal name.</summary>
    public string Name { get; set; } = "";
}

/// <summary>Identifies a direct child and the properties animated by a layer.</summary>
public sealed class AnimationLayerTarget
{
    /// <summary>Gets or sets the child's stable identifier.</summary>
    public string TargetId { get; set; } = "";
    /// <summary>Gets or sets the selected property names.</summary>
    public List<string> Properties { get; set; } = new();
}

/// <summary>A snapshot of selected child properties at a frame.</summary>
public sealed class AnimationKeyframe
{
    /// <summary>Gets or sets the whole-frame position.</summary>
    public int Frame { get; set; }
    /// <summary>Gets or sets whether supported values interpolate toward the next pose.</summary>
    public bool Interpolate { get; set; }
    /// <summary>Gets or sets whether individual editor move and delete operations are blocked.</summary>
    public bool Locked { get; set; }
    /// <summary>Gets or sets legacy single-child values.</summary>
    public Dictionary<string, JsonElement> Values { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Gets or sets serialized values indexed by child identifier and property name.</summary>
    public Dictionary<string, Dictionary<string, JsonElement>> TargetValues { get; set; } = new(StringComparer.Ordinal);
}
