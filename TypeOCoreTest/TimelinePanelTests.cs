using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeDCore.View.Panels;
using TypeDCore.ViewModel.Panels;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using System.Text.Json;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class TimelinePanelTests
{
    [Fact]
    public void EventMarkers_RoundTripMoveAndPreviewOnlyDuringPlayback()
    {
        var model = new TimelinePanelViewModel();
        model.LoadClip(new AnimationClip { EndFrame = 9, FramesPerSecond = 10, Loop = true,
            Layers = new() { new() { Name = "Enabled" }, new() { Name = "Disabled", Disabled = true } } },
            new Dictionary<string, Component>());
        var layer = model.SelectedLayer;
        model.AddEvent("Footstep");
        model.CurrentFrame = 4;
        model.AddEvent("Footstep");
        model.SelectedLayer = model.Layers[1];
        model.CurrentFrame = 2;
        model.AddEvent("Muted");
        var copy = AnimationClip.FromJson(model.ExportClip().ToJson());
        Assert.Equal(new[] { "Footstep", "Footstep" }, copy.Layers[0].Events.Select(item => item.Name));
        model.SelectedLayer = layer;
        model.SelectEvent(layer, layer.Events[1]);
        model.MoveEvent(0);
        Assert.Equal(4, model.SelectedEvent.Frame);
        model.MoveEvent(7);
        Assert.Equal(7, model.SelectedEvent.Frame);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.EndFrame = 6);
        var emitted = new List<string>();
        model.PreviewEvents += emitted.AddRange;
        model.SelectFrame(0);
        Assert.Empty(emitted);
        model.TogglePlayback();
        model.Advance(1.0);
        Assert.Equal(new[] { "Footstep", "Footstep", "Footstep" }, emitted);
        model.Pause();
        model.PreviewEventsEnabled = false;
        model.SelectFrame(0);
        model.TogglePlayback();
        model.Advance(1.0);
        Assert.Equal(3, emitted.Count);
    }

    [Fact]
    public void ActiveLayer_IsExplicitBatchedAndPreservesSelectedKeysAndOtherLayerSettings()
    {
        var clip = new AnimationClip { Layers = new()
        {
            new() { Name = "Idle", Blend = true, Weight = 0.3, Keyframes = new() { new() { Frame = 2, Locked = true } } },
            new() { Name = "Walk" }, new() { Name = "Run", Disabled = true }
        } };
        var model = new TimelinePanelViewModel();
        model.LoadClip(clip, new Dictionary<string, Component>());
        var edits = 0;
        model.Edited += () => edits++;
        model.SelectedLayer = model.Layers[2];
        model.SelectedLayer = model.Layers[0];
        model.SelectKeyframe(model.SelectedLayer, 2);
        Assert.Equal(0, edits);
        Assert.Equal(new[] { false, false, true }, model.Layers.Select(layer => layer.Disabled));
        model.SetActiveLayer();
        Assert.Equal(1, edits);
        Assert.Equal(new[] { false, true, true }, model.Layers.Select(layer => layer.Disabled));
        Assert.Equal(2, model.SelectedKeyframe);
        var saved = model.ExportClip();
        Assert.True(saved.Layers[0].Blend);
        Assert.Equal(0.3, saved.Layers[0].Weight);
        Assert.True(saved.Layers[0].Keyframes[0].Locked);
        model.SetActiveLayer();
        Assert.Equal(1, edits);
        var before = saved.ToJson();
        Assert.Throws<ArgumentOutOfRangeException>(() => saved.SetActiveLayer(3));
        Assert.Equal(before, saved.ToJson());
        model.LoadClip(saved, new Dictionary<string, Component>());
        Assert.Equal(new[] { false, true, true }, model.Layers.Select(layer => layer.Disabled));
    }

    [Fact]
    public void GeneratedKeyframes_MergeAtomicallyPreservingOtherValuesAndSettings()
    {
        var child = new Component();
        foreach (var name in new[] { "TileWidth", "TileHeight", "CurrentFrame", "Amount" })
            child.Properties.Add(new Property { Name = name, Type = typeof(int), Value = 0 });
        child.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = "sprite" });
        var clip = new AnimationClip { EndFrame = 2, Layers = new()
        {
            new() { Targets = new() { new() { TargetId = "sprite", Properties = new() { "Amount" } } },
                Keyframes = new() { new() { Frame = 0, Interpolate = true, TargetValues = new()
                {
                    ["sprite"] = new() { ["Amount"] = JsonSerializer.SerializeToElement(9) },
                    ["other"] = new() { ["Amount"] = JsonSerializer.SerializeToElement(7) }
                } } } }
        } };
        var model = new TimelinePanelViewModel();
        model.LoadClip(clip, new Dictionary<string, Component> { ["sprite"] = child });
        var oldLayer = model.SelectedLayer;
        var oldTarget = model.SelectedLayerTarget;
        var edits = 0;
        model.Edited += () => edits++;
        Dictionary<string, JsonElement> Pose(int frame) => new()
        {
            ["TileWidth"] = JsonSerializer.SerializeToElement(8),
            ["TileHeight"] = JsonSerializer.SerializeToElement(4),
            ["CurrentFrame"] = JsonSerializer.SerializeToElement(frame)
        };
        model.MergeTargetKeyframes(oldLayer, oldTarget, new Dictionary<int, Dictionary<string, JsonElement>>
        {
            [0] = Pose(1), [4] = Pose(2)
        }, 5);
        Assert.Equal(1, edits);
        Assert.Equal(24, model.FramesPerSecond);
        Assert.Equal(5, model.EndFrame);
        var saved = model.ExportClip().Layers.Single();
        Assert.True(new[] { "Amount", "TileWidth", "TileHeight", "CurrentFrame" }.ToHashSet().SetEquals(saved.Targets[0].Properties));
        Assert.True(saved.Keyframes[0].Interpolate);
        Assert.Equal(9, saved.Keyframes[0].TargetValues["sprite"]["Amount"].GetInt32());
        Assert.Equal(7, saved.Keyframes[0].TargetValues["other"]["Amount"].GetInt32());
        Assert.Equal(2, saved.Keyframes[1].TargetValues["sprite"]["CurrentFrame"].GetInt32());
        Assert.Throws<InvalidOperationException>(() => model.MergeTargetKeyframes(oldLayer, oldTarget,
            new Dictionary<int, Dictionary<string, JsonElement>> { [1] = Pose(0) }, 5));

        model.SelectKeyframe(model.SelectedLayer, 4);
        model.KeyframeLocked = true;
        var before = model.ExportClip().ToJson();
        edits = 0;
        Assert.Throws<InvalidOperationException>(() => model.MergeTargetKeyframes(model.SelectedLayer, model.SelectedLayerTarget,
            new Dictionary<int, Dictionary<string, JsonElement>> { [0] = Pose(5), [4] = Pose(6) }, 10));
        Assert.Equal(before, model.ExportClip().ToJson());
        Assert.Equal(0, edits);
    }

    [Fact]
    public void Layers_ReorderAndRemoveWithoutLosingOtherMarkers()
    {
        var model = new TimelinePanelViewModel();
        model.AddLayer();
        var first = model.SelectedLayer;
        model.CurrentFrame = 12;
        model.AddKeyframe();
        model.AddLayer();
        var second = model.SelectedLayer;
        second.Name = "Movement";
        model.MoveLayer(-1);
        Assert.Equal(new[] { second, first }, model.Layers);
        Assert.False(model.CanMoveUp);
        Assert.True(model.CanMoveDown);
        model.RemoveLayer();
        Assert.Same(first, model.SelectedLayer);
        Assert.Equal(new[] { 12 }, first.Keyframes);
        model.RemoveLayer();
        Assert.Empty(model.Layers);
        Assert.Null(model.SelectedLayer);
        Assert.False(model.HasSelectedKeyframe);
    }

    [Fact]
    public void Keyframes_AreUniquePerLayerAndDraggingRejectsCollisions()
    {
        var model = new TimelinePanelViewModel();
        model.AddLayer();
        var first = model.SelectedLayer;
        model.CurrentFrame = 10;
        model.AddKeyframe();
        model.AddKeyframe();
        model.CurrentFrame = 20;
        model.AddKeyframe();
        model.SelectKeyframe(first, 10);
        model.MoveKeyframe(20);
        Assert.Equal(10, model.SelectedKeyframe);
        model.MoveKeyframe(-5);
        Assert.Equal(new[] { 0, 20 }, first.Keyframes);
        model.AddLayer();
        model.CurrentFrame = 20;
        model.AddKeyframe();
        model.RemoveKeyframe();
        Assert.Empty(model.SelectedLayer.Keyframes);
        Assert.Equal(new[] { 0, 20 }, first.Keyframes);
        Assert.False(model.HasSelectedKeyframe);
    }

    [Fact]
    public void KeyframeLocks_PersistAndProtectMovesAndDeletesButAllowLayerRemoval()
    {
        var model = new TimelinePanelViewModel();
        model.AddLayer();
        var layer = model.SelectedLayer;
        model.CurrentFrame = 10;
        model.AddKeyframe();
        model.KeyframeLocked = true;
        Assert.False(model.CanRemoveKeyframe);
        model.MoveKeyframe(12);
        model.RemoveKeyframe();
        Assert.Equal(new[] { 10 }, layer.Keyframes);
        model.Interpolate = true;
        model.AddKeyframe();
        Assert.True(model.KeyframeLocked);
        var saved = AnimationClip.FromJson(model.ExportClip().ToJson());
        model.LoadClip(saved, new Dictionary<string, Component>());
        Assert.True(model.KeyframeLocked);
        Assert.True(model.Interpolate);
        model.KeyframeLocked = false;
        Assert.True(model.CanRemoveKeyframe);
        model.MoveKeyframe(12);
        Assert.Equal(new[] { 12 }, model.SelectedLayer.Keyframes);
        model.RemoveKeyframe();
        Assert.Empty(model.SelectedLayer.Keyframes);
        Assert.True(saved.Layers[0].Keyframes[0].Locked);
        model.AddKeyframe();
        model.KeyframeLocked = true;
        model.RemoveLayer();
        Assert.Empty(model.Layers);
    }

    [Fact]
    public void TimelineBounds_PreserveKeysAndClampScrubbingAndStepping()
    {
        var model = new TimelinePanelViewModel();
        model.AddLayer();
        model.CurrentFrame = 80;
        model.AddKeyframe();
        Assert.Throws<ArgumentOutOfRangeException>(() => model.EndFrame = 79);
        model.EndFrame = 80;
        model.CurrentFrame = 1000;
        Assert.Equal(80, model.CurrentFrame);
        model.TogglePlayback();
        model.Step(-1);
        Assert.False(model.IsPlaying);
        Assert.Equal(0, model.CurrentFrame);
        model.SelectKeyframe(model.SelectedLayer, 80);
        model.RemoveKeyframe();
        model.EndFrame = 10;
        Assert.Equal(10, model.CurrentFrame);
    }

    [Fact]
    public void Playback_AccumulatesPartialFramesStopsAtEndAndRestarts()
    {
        var model = new TimelinePanelViewModel { EndFrame = 10, FramesPerSecond = 10 };
        model.TogglePlayback();
        model.Advance(0.04);
        model.Advance(0.04);
        Assert.Equal(0, model.CurrentFrame);
        model.Advance(0.04);
        Assert.Equal(1, model.CurrentFrame);
        model.Advance(5);
        Assert.Equal(10, model.CurrentFrame);
        Assert.False(model.IsPlaying);
        model.TogglePlayback();
        Assert.Equal(0, model.CurrentFrame);
        model.Advance(0.2);
        model.Pause();
        model.Advance(1);
        Assert.Equal(2, model.CurrentFrame);
    }

    [Fact]
    public void Looping_PreservesOvershootAcrossMultipleCyclesAndScrubbingResetsFraction()
    {
        var model = new TimelinePanelViewModel { EndFrame = 9, FramesPerSecond = 10, Loop = true };
        model.TogglePlayback();
        model.Advance(2.35);
        Assert.Equal(3, model.CurrentFrame);
        Assert.True(model.IsPlaying);
        model.CurrentFrame = 3;
        model.Advance(0.06);
        Assert.Equal(3, model.CurrentFrame);
        model.Advance(0.06);
        Assert.Equal(4, model.CurrentFrame);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.Advance(double.NaN));
    }

    [Fact]
    public void SavedTimeline_CapturesUpdatesAndMovesIndependentPoses()
    {
        var target = new Component { ClassName = "Triangle", Namespace = "Game" };
        target.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = "triangle" });
        target.Properties.Add(new Property { Name = "Amount", Type = typeof(int), Value = 10 });
        var original = new AnimationClip();
        var model = new TimelinePanelViewModel();
        model.LoadClip(original, new Dictionary<string, Component> { [target.ID] = target });
        var amount = 10;
        model.CapturePose = (_, _) => new Dictionary<string, JsonElement>
        {
            ["Amount"] = JsonSerializer.SerializeToElement(amount)
        };
        model.AddLayer();
        model.AddTarget();
        model.AddKeyframe();
        model.Interpolate = true;
        var saved = model.ExportClip();
        amount = 30;
        model.AddKeyframe();
        Assert.Equal(30, model.ExportClip().Layers[0].Keyframes[0].TargetValues[target.ID]["Amount"].GetInt32());
        Assert.Equal(10, saved.Layers[0].Keyframes[0].TargetValues[target.ID]["Amount"].GetInt32());
        Assert.True(model.Interpolate);
        model.MoveKeyframe(20);
        Assert.Equal(20, model.ExportClip().Layers[0].Keyframes[0].Frame);
        Assert.Empty(original.Layers);
        model.LoadClip(saved, new Dictionary<string, Component> { [target.ID] = target });
        Assert.Equal(10, model.ExportClip().Layers[0].Keyframes[0].TargetValues[target.ID]["Amount"].GetInt32());
        Assert.True(model.CanAddLayer);
    }

    [Fact]
    public void Layers_StoreMultipleChildrenPropertySelectionsAndSharedTargets()
    {
        Component Child(string id, int value)
        {
            var child = new Component { ClassName = id };
            child.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = id });
            child.Properties.Add(new Property { Name = "Amount", Type = typeof(int), Value = value });
            child.Properties.Add(new Property { Name = "Enabled", Type = typeof(bool), Value = true });
            return child;
        }
        var first = Child("first", 10);
        var second = Child("second", 20);
        var targets = new Dictionary<string, Component> { [first.ID] = first, [second.ID] = second };
        var model = new TimelinePanelViewModel();
        model.LoadClip(new AnimationClip(), targets);
        model.CapturePose = (child, selected) => child.Properties.Where(property => selected.Contains(property.Name))
            .ToDictionary(property => property.Name, property => JsonSerializer.SerializeToElement(property.Value));
        model.AddLayer();
        model.SelectedTarget = first;
        model.AddTarget();
        model.SelectedLayerTarget.Properties.Single(property => property.Name == "Enabled").IsSelected = false;
        model.SelectedTarget = second;
        model.AddTarget();
        model.AddKeyframe();
        model.AddLayer();
        model.SelectedTarget = first;
        model.AddTarget();
        model.SelectedLayer.Blend = true;
        model.SelectedLayer.BlendWeight = 35;
        model.AddKeyframe();
        var saved = AnimationClip.FromJson(model.ExportClip().ToJson());
        Assert.Equal(2, saved.Layers.Count);
        Assert.Equal(new[] { "first", "second" }, saved.Layers[0].Targets.Select(target => target.TargetId));
        Assert.Equal(new[] { "Amount" }, saved.Layers[0].Targets[0].Properties);
        Assert.Single(saved.Layers[0].Keyframes[0].TargetValues["first"]);
        Assert.True(saved.Layers[1].Blend);
        Assert.Equal(0.35, saved.Layers[1].Weight, 5);
        model.LoadClip(saved, targets);
        Assert.Equal(2, model.Layers[0].Targets.Count);
        Assert.Equal("first", Assert.Single(model.Layers[1].Targets).Id);
        model.SelectedLayer = model.Layers[0];
        model.SelectedLayerTarget = model.SelectedLayer.Targets[0];
        model.RemoveTarget();
        var updated = model.ExportClip();
        Assert.Single(updated.Layers[0].Targets);
        Assert.DoesNotContain("first", updated.Layers[0].Keyframes[0].TargetValues.Keys);
        Assert.Single(updated.Layers[1].Targets);
    }

    [Fact]
    public async Task Panel_ShowsInterpolationOnlyBetweenAdjacentKeyframesAndUpdatesAfterEdits()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            var window = new Window { Content = panel, Width = 1000, Height = 460 };
            window.Show();
            try
            {
                var surface = panel.FindControl<Panel>("SurfaceHost").Children.Single();
                void Layout()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                int Pixel(int frame)
                {
                    Layout();
                    using var rendered = window.CaptureRenderedFrame();
                    Assert.NotNull(rendered);
                    using var buffer = rendered.Lock();
                    var position = surface.TranslatePoint(new Point(12 + frame * model.PixelsPerFrame, 50), window).Value
                        * window.RenderScaling;
                    return System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address,
                        (int)Math.Round(position.Y) * buffer.RowBytes + (int)Math.Round(position.X) * 4);
                }

                model.AddLayer();
                var layer = model.SelectedLayer;
                model.AddKeyframe();
                model.CurrentFrame = 10;
                model.AddKeyframe();
                model.CurrentFrame = 20;
                model.AddKeyframe();
                model.SelectKeyframe(layer, 0);
                var heldFirst = Pixel(5);
                var heldSecond = Pixel(15);
                model.Interpolate = true;
                Assert.NotEqual(heldFirst, Pixel(5));
                Assert.Equal(heldSecond, Pixel(15));
                model.Interpolate = false;
                Assert.Equal(heldFirst, Pixel(5));
                model.SelectKeyframe(layer, 20);
                var afterLast = Pixel(25);
                model.Interpolate = true;
                Assert.Equal(afterLast, Pixel(25));

                model.SelectKeyframe(layer, 0);
                model.Interpolate = true;
                var heldBeforeMove = Pixel(12);
                model.SelectKeyframe(layer, 10);
                model.MoveKeyframe(15);
                Assert.NotEqual(heldBeforeMove, Pixel(12));
                model.RemoveKeyframe();
                Assert.NotEqual(heldBeforeMove, Pixel(12));

                model.SelectKeyframe(layer, 20);
                model.RemoveKeyframe();
                model.CurrentFrame = 180;
                model.AddKeyframe();
                var scroll = panel.FindControl<ScrollViewer>("TimelineScroll");
                Layout();
                scroll.Offset = new Vector(500, 0);
                model.SelectKeyframe(layer, 0);
                model.Interpolate = false;
                var scrolledHeld = Pixel(80);
                model.Interpolate = true;
                Assert.NotEqual(scrolledHeld, Pixel(80));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Panel_TimelineMenusLockMarkersAndKeyboardEditsOnlyTheFocusedTimeline()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            model.AddLayer();
            var first = model.SelectedLayer;
            model.AddLayer();
            var second = model.SelectedLayer;
            var window = new Window { Content = panel, Width = 1100, Height = 520 };
            window.Show();
            try
            {
                var surface = panel.FindControl<Panel>("SurfaceHost").Children.Single();
                var scroll = panel.FindControl<ScrollViewer>("TimelineScroll");
                void Layout()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                Point At(int frame, double y) => surface.TranslatePoint(new Point(12 + frame * model.PixelsPerFrame, y), window).Value;
                ContextMenu OpenMenu(int frame, double y)
                {
                    Layout();
                    var point = At(frame, y);
                    window.MouseMove(point, RawInputModifiers.None);
                    window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
                    window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                    Assert.True(scroll.ContextMenu.IsOpen);
                    return scroll.ContextMenu;
                }
                void Invoke(ContextMenu menu, string header)
                {
                    var item = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));
                    Assert.True(item.IsEnabled);
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    menu.Close();
                    Layout();
                }
                void Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    window.KeyPress(key, modifiers, default, null);
                    window.KeyRelease(key, modifiers, default, null);
                    Layout();
                }
                void Select(int frame)
                {
                    Layout();
                    window.MouseDown(At(frame, 50), MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(At(frame, 50), MouseButton.Left, RawInputModifiers.None);
                }
                int MarkerPixel(int frame)
                {
                    Layout();
                    using var rendered = window.CaptureRenderedFrame();
                    Assert.NotNull(rendered);
                    using var buffer = rendered.Lock();
                    var point = At(frame, 50) * window.RenderScaling;
                    return System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address,
                        (int)Math.Round(point.Y) * buffer.RowBytes + (int)Math.Round(point.X) * 4) & 0xFFFFFF;
                }

                var menu = OpenMenu(20, 10);
                Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Remove layer"));
                Invoke(menu, "Add keyframe");
                Assert.Equal(new[] { 20 }, second.Keyframes);
                Layout();
                scroll.Offset = new Vector(100, 0);
                menu = OpenMenu(30, 50);
                Assert.Same(first, model.SelectedLayer);
                Assert.Equal(30, model.CurrentFrame);
                foreach (var header in new[] { "Add layer", "Remove layer", "Disable layer", "Animation blending..." })
                    Assert.Contains(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, header));
                Invoke(menu, "Add keyframe");
                Assert.Equal(new[] { 30 }, first.Keyframes);
                var unlockedPixel = MarkerPixel(30);
                Invoke(OpenMenu(30, 50), "Lock keyframe");
                Assert.True(model.KeyframeLocked);
                Assert.Equal(0, MarkerPixel(30));
                Assert.NotEqual(0, unlockedPixel);
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(),
                    button => Equals(button.Content, "Remove keyframe"));
                menu = OpenMenu(30, 50);
                Assert.False(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Remove keyframe")).IsEnabled);
                Invoke(menu, "Interpolate");
                Assert.True(model.Interpolate);
                menu = OpenMenu(30, 50);
                Assert.True(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Interpolate")).IsChecked);
                menu.Close();
                Key(Avalonia.Input.Key.Delete);
                Key(Avalonia.Input.Key.Right, RawInputModifiers.Shift);
                Assert.Equal(new[] { 30 }, first.Keyframes);
                Assert.Equal(30, model.CurrentFrame);
                window.MouseDown(At(30, 50), MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(At(40, 50), RawInputModifiers.LeftMouseButton);
                window.MouseUp(At(40, 50), MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(new[] { 30 }, first.Keyframes);

                Invoke(OpenMenu(30, 50), "Unlock keyframe");
                Assert.False(model.KeyframeLocked);
                Assert.NotEqual(0, MarkerPixel(30));
                Key(Avalonia.Input.Key.Right, RawInputModifiers.Shift);
                Assert.Equal(new[] { 31 }, first.Keyframes);
                Assert.Equal(31, model.CurrentFrame);
                model.CurrentFrame = 32;
                model.AddKeyframe();
                Select(31);
                Key(Avalonia.Input.Key.Right, RawInputModifiers.Shift);
                Assert.Equal(new[] { 31, 32 }, first.Keyframes);
                Key(Avalonia.Input.Key.Left, RawInputModifiers.Shift);
                Assert.Equal(new[] { 30, 32 }, first.Keyframes);
                Key(Avalonia.Input.Key.Right);
                Assert.Equal(31, model.CurrentFrame);
                Assert.Equal(30, model.SelectedKeyframe);
                Key(Avalonia.Input.Key.Left);
                Assert.Equal(30, model.CurrentFrame);
                var name = panel.GetVisualDescendants().OfType<TextBox>().Single(text => ReferenceEquals(text.DataContext, first));
                name.Focus();
                Key(Avalonia.Input.Key.Delete);
                Assert.Equal(new[] { 30, 32 }, first.Keyframes);
                Select(30);
                Key(Avalonia.Input.Key.Delete);
                Assert.Equal(new[] { 32 }, first.Keyframes);
                Invoke(OpenMenu(32, 50), "Remove keyframe");
                Assert.Empty(first.Keyframes);
                scroll.Offset = default;
                Select(5);
                Key(Avalonia.Input.Key.Right, RawInputModifiers.Shift);
                Assert.Equal(6, model.CurrentFrame);
                Assert.Null(model.SelectedKeyframe);
                Assert.Equal(new[] { 20 }, second.Keyframes);
                model.EndFrame = 40;
                model.PixelsPerFrame = 2;
                name.Focus();
                Layout();
                var empty = scroll.TranslatePoint(new Point(surface.Bounds.Width + 24, 50), window).Value;
                window.MouseDown(empty, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(empty, MouseButton.Left, RawInputModifiers.None);
                Assert.True(surface.IsFocused);
                Key(Avalonia.Input.Key.Right);
                Assert.Equal(7, model.CurrentFrame);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Panel_BindsControlsScrubsAndDragsMarkersAndPausesOnClose()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            var toolbar = panel.CreateToolbarControl();
            var timelineToolbar = panel.CreateTimelineToolbarControl();
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(timelineToolbar, Avalonia.Controls.Dock.Top);
            var window = new Window
            {
                Content = new DockPanel { Children = { toolbar, timelineToolbar, panel } }, Width = 1000, Height = 460
            };
            window.Show();
            try
            {
                void Click(string label) => window.GetVisualDescendants().OfType<Button>()
                    .Single(button => label == "Add layer" ? button.Name == "AddLayerButton"
                        : Equals(button.Content, label) || AutomationProperties.GetName(button) == label)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Layout()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                Assert.Equal(new[] { "Start", "Previous", "Next", "Play" },
                    toolbar.Children.OfType<Button>().Where(button => button is not Avalonia.Controls.Primitives.ToggleButton).Select(AutomationProperties.GetName));
                Assert.Equal("Play", AutomationProperties.GetName(toolbar.Children.Last()));
                Assert.All(toolbar.Children.OfType<Button>().Where(button => button is not Avalonia.Controls.Primitives.ToggleButton), button =>
                    Assert.NotNull(Assert.IsType<PathIcon>(button.Content).Data));
                Click("Add layer");
                Layout();
                Assert.Single(model.Layers);
                panel.FindControl<NumericUpDown>("FrameInput").Value = 10;
                Layout();
                Assert.Equal(10, model.CurrentFrame);
                Click("Add keyframe");
                var host = panel.FindControl<Panel>("SurfaceHost");
                var surface = host.Children.Single();
                Point At(int frame, double y) => surface.TranslatePoint(
                    new Point(12 + frame * model.PixelsPerFrame, y), window).Value;
                Layout();
                window.MouseDown(At(15, 10), MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(At(18, 10), RawInputModifiers.LeftMouseButton);
                window.MouseUp(At(18, 10), MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(18, model.CurrentFrame);
                window.MouseDown(At(10, 50), MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(At(25, 50), RawInputModifiers.LeftMouseButton);
                window.MouseUp(At(25, 50), MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(new[] { 25 }, model.SelectedLayer.Keyframes);
                Assert.Equal(25, model.SelectedKeyframe);
                Click("Add layer");
                Layout();
                var second = model.SelectedLayer;
                var names = panel.GetVisualDescendants().OfType<TextBox>()
                    .Where(text => text.DataContext is TimelineLayer).ToList();
                var firstName = names.Single(text => ReferenceEquals(text.DataContext, model.Layers[0]));
                var secondName = names.Single(text => ReferenceEquals(text.DataContext, second));
                Assert.Equal(36, secondName.TranslatePoint(default, window).Value.Y
                    - firstName.TranslatePoint(default, window).Value.Y, 1);
                var grip = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "LayerDragHandle" && ReferenceEquals(border.DataContext, second));
                var from = grip.TranslatePoint(new Point(8, 16), window).Value;
                var to = firstName.TranslatePoint(new Point(8, 2), window).Value;
                window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                Assert.Same(second, model.Layers[0]);
                Assert.Same(second, model.SelectedLayer);
                Layout();
                var row = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => ReferenceEquals(border.DataContext, second) && border.ContextMenu != null);
                var namePoint = panel.GetVisualDescendants().OfType<TextBox>()
                    .Single(text => ReferenceEquals(text.DataContext, second)).TranslatePoint(new Point(8, 8), window).Value;
                window.MouseDown(namePoint, MouseButton.Right, RawInputModifiers.None);
                window.MouseUp(namePoint, MouseButton.Right, RawInputModifiers.None);
                Assert.True(row.ContextMenu.IsOpen);
                row.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Remove layer"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                row.ContextMenu.Close();
                Assert.Equal(new[] { 25 }, model.SelectedLayer.Keyframes);
                model.PixelsPerFrame = 16;
                Layout();
                Assert.Equal(240 * 16 + 24, surface.Bounds.Width);
                var scroll = panel.FindControl<ScrollViewer>("TimelineScroll");
                firstName = panel.GetVisualDescendants().OfType<TextBox>()
                    .Single(text => ReferenceEquals(text.DataContext, model.SelectedLayer));
                var layerX = firstName.TranslatePoint(default, window).Value.X;
                scroll.Offset = new Vector(600, 0);
                Layout();
                Assert.Equal(layerX, firstName.TranslatePoint(default, window).Value.X, 1);
                window.MouseDown(At(50, 10), MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(At(50, 10), MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(50, model.CurrentFrame);
                using var rendered = window.CaptureRenderedFrame();
                Assert.NotNull(rendered);
                Click("Previous");
                Assert.Equal(49, model.CurrentFrame);
                Click("Next");
                Assert.Equal(50, model.CurrentFrame);
                Click("Start");
                Assert.Equal(0, model.CurrentFrame);
                var play = toolbar.Children.OfType<Button>().Last();
                var playIcon = Assert.IsType<PathIcon>(play.Content);
                var playGeometry = playIcon.Data;
                Click("Play");
                Assert.True(model.IsPlaying);
                Assert.Equal("Pause", AutomationProperties.GetName(play));
                Assert.Equal("Pause", ToolTip.GetTip(play));
                Assert.NotSame(playGeometry, playIcon.Data);
                Click("Pause");
                Assert.False(model.IsPlaying);
                Assert.Equal("Play", AutomationProperties.GetName(play));
                Assert.Equal("Play", ToolTip.GetTip(play));
                Click("Play");
                Click("Next");
                Assert.False(model.IsPlaying);
                Assert.Equal(1, model.CurrentFrame);
                Assert.Equal("Play", ToolTip.GetTip(play));
                Click("Play");
                window.Close();
                Assert.False(model.IsPlaying);
                Assert.Equal(new[] { 25 }, model.SelectedLayer.Keyframes);
                panel.Dispose();
                Assert.False(toolbar.IsEnabled);
                Assert.False(timelineToolbar.IsEnabled);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ToolbarGroups_BindLoopTimelineSettingsAndKeyframeRecording()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            var control = panel.CreateToolbarControl();
            var timeline = panel.CreateTimelineToolbarControl();
            DockPanel.SetDock(control, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(timeline, Avalonia.Controls.Dock.Top);
            var window = new Window
            {
                Content = new DockPanel { Children = { control, timeline, panel } }, Width = 1200, Height = 480
            };
            window.Show();
            try
            {
                var loop = Assert.Single(control.Children.OfType<CheckBox>());
                var preview = Assert.Single(control.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>(),
                    button => button.Name == "PreviewEventsToggle");
                preview.IsChecked = false;
                Assert.False(model.PreviewEventsEnabled);
                loop.IsChecked = true;
                Assert.True(model.Loop);
                model.Loop = false;
                Assert.False(loop.IsChecked);
                var statusBar = panel.FindControl<Border>("TimelineStatusBar");
                var inputs = statusBar.GetVisualDescendants().OfType<NumericUpDown>().ToDictionary(input => input.Name);
                Assert.Equal(3, inputs.Count);
                Assert.Empty(timeline.GetVisualDescendants().OfType<NumericUpDown>());
                Assert.All(inputs.Values, input => Assert.False(input.ShowButtonSpinner));
                inputs["FrameInput"].Value = 10;
                Assert.Equal(10, model.CurrentFrame);
                model.CurrentFrame = 12;
                Assert.Equal(12, inputs["FrameInput"].Value);
                inputs["EndInput"].Value = 30;
                Assert.Equal(30, model.EndFrame);
                Assert.Equal(30, inputs["FrameInput"].Maximum);
                inputs["FpsInput"].Value = 12;
                Assert.Equal(12, model.FramesPerSecond);
                var status = panel.FindControl<TextBlock>("TimelineStatusText");
                Assert.Equal($"31 frames | {31d / 12:0.000} s", status.Text);
                Assert.Empty(timeline.Children.OfType<Slider>());
                var zoom = panel.FindControl<Slider>("ZoomSlider");
                zoom.Value = 16;
                Assert.Equal(16, model.PixelsPerFrame);
                model.PixelsPerFrame = 20;
                Assert.Equal(20, zoom.Value);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var thumb = Assert.Single(zoom.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>());
                Assert.InRange(thumb.TranslatePoint(default, zoom).Value.Y, 0, zoom.Bounds.Height - thumb.Bounds.Height);
                var thumbCenter = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window).Value;
                window.MouseDown(thumbCenter, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(thumbCenter + new Vector(10, 0), RawInputModifiers.LeftMouseButton);
                window.MouseUp(thumbCenter + new Vector(10, 0), MouseButton.Left, RawInputModifiers.None);
                Assert.InRange(model.PixelsPerFrame, 20.01, 40);
                var interpolate = Assert.Single(timeline.Children.OfType<CheckBox>());
                var add = Assert.Single(timeline.Children.OfType<Button>(), button => button.Name == "AddKeyframeButton");
                Assert.Equal("AddKeyframeButton", add.Name);
                Assert.Single(timeline.Children.OfType<Button>(), button => button.Name == "AddEventButton");
                Assert.NotNull(Assert.IsType<PathIcon>(add.Content).Data);
                Assert.Equal("Add keyframe", AutomationProperties.GetName(add));
                Assert.False(add.IsEnabled);
                Assert.False(interpolate.IsEnabled);
                model.AddLayer();
                Assert.True(add.IsEnabled);
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { 12 }, model.SelectedLayer.Keyframes);
                Assert.Equal(12, inputs["EndInput"].Minimum);
                Assert.True(interpolate.IsEnabled);
                interpolate.IsChecked = true;
                Assert.True(model.Interpolate);
                model.SelectFrame(2);
                Assert.Equal(2, inputs["FrameInput"].Value);
                Assert.False(interpolate.IsEnabled);
                Assert.False(interpolate.IsChecked);
                Assert.Equal($"31 frames | {31d / 12:0.000} s", status.Text);
                inputs["EndInput"].Value = 29;
                Assert.Equal($"30 frames | {2.5:0.000} s", status.Text);
                inputs["FpsInput"].Value = 24;
                Assert.Equal($"30 frames | {1.25:0.000} s", status.Text);
                model.LoadClip(new AnimationClip { EndFrame = 59, FramesPerSecond = 20 }, new Dictionary<string, Component>());
                Assert.Equal($"60 frames | {3d:0.000} s", status.Text);
                Assert.Equal(59, inputs["EndInput"].Value);
                Assert.Equal(20, inputs["FpsInput"].Value);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.InRange(statusBar.Bounds.Height, 18, 24);
                Assert.All(inputs.Values, input =>
                {
                    Assert.InRange(input.Bounds.Height, 18, 20);
                    var editor = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
                    Assert.InRange(editor.Bounds.Height, 14, 20);
                });
                var statusContent = panel.FindControl<StackPanel>("TimelineStatusContent");
                Assert.Equal(statusBar.Bounds.Width,
                    statusContent.TranslatePoint(new Point(statusContent.Bounds.Width, 0), statusBar).Value.X, 1);
                var scroll = panel.FindControl<ScrollViewer>("TimelineScroll");
                Assert.True(statusBar.TranslatePoint(default, panel).Value.Y
                    > scroll.TranslatePoint(new Point(0, scroll.Bounds.Height), panel).Value.Y);
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(),
                    button => Equals(button.Content, "Add keyframe") || Equals(button.Content, "Remove keyframe"));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Panel_LayerDragMovesAcrossMultipleRowsAndCancelsWithoutEdits()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            for (var index = 0; index < 4; index++)
            {
                model.AddLayer();
                model.CurrentFrame = index * 10;
                model.AddKeyframe();
            }
            var original = model.Layers.ToArray();
            model.SelectKeyframe(original[0], 0);
            var edits = 0;
            model.Edited += () => edits++;
            var window = new Window { Content = panel, Width = 1100, Height = 520 };
            window.Show();
            try
            {
                void Layout()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                Point Grip(TimelineLayer layer)
                {
                    Layout();
                    return panel.GetVisualDescendants().OfType<Border>()
                        .Single(border => border.Name == "LayerDragHandle" && ReferenceEquals(border.DataContext, layer))
                        .TranslatePoint(new Point(8, 16), window).Value;
                }
                void BeginDrag(TimelineLayer layer, Point to)
                {
                    window.MouseDown(Grip(layer), MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                }
                var bottom = Grip(original[3]) + new Vector(0, 15);
                BeginDrag(original[0], bottom);
                Assert.True(panel.FindControl<Border>("LayerDropIndicator").IsVisible);
                window.MouseUp(bottom, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(new[] { original[1], original[2], original[3], original[0] }, model.Layers);
                Assert.Same(original[0], model.SelectedLayer);
                Assert.Equal(0, model.SelectedKeyframe);
                Assert.Equal(1, edits);
                var top = Grip(original[1]) - new Vector(0, 15);
                BeginDrag(original[0], top);
                window.MouseUp(top, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(original, model.Layers);
                Assert.Equal(2, edits);

                top = Grip(original[0]) - new Vector(0, 15);
                BeginDrag(original[2], top);
                panel.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.False(panel.FindControl<Border>("LayerDropIndicator").IsVisible);
                window.MouseUp(top, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(original, model.Layers);
                var outside = new Point(window.Width - 10, window.Height - 10);
                BeginDrag(original[0], outside);
                Assert.False(panel.FindControl<Border>("LayerDropIndicator").IsVisible);
                window.MouseUp(outside, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(original, model.Layers);
                Assert.Equal(2, edits);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Panel_SectionsScrollIndependently()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            var targets = new Dictionary<string, Component>();
            for (var i = 0; i < 40; i++)
            {
                var child = new Component { ClassName = "Shape" };
                child.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = $"shape{i}" });
                child.Properties.Add(new Property { Name = "Amount", Type = typeof(int), Value = i });
                targets.Add(child.ID, child);
            }
            model.LoadClip(new AnimationClip(), targets);
            for (var i = 0; i < 20; i++) model.AddLayer();
            foreach (var child in targets.Values)
            {
                model.SelectedTarget = child;
                model.AddTarget();
            }
            var window = new Window { Content = panel, Width = 1100, Height = 460 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var layers = panel.FindControl<ScrollViewer>("LayersScroll");
                var timeline = panel.FindControl<ScrollViewer>("TimelineScroll");
                var children = panel.FindControl<ScrollViewer>("ChildrenScroll");
                Assert.True(layers.Extent.Height > layers.Viewport.Height);
                Assert.True(timeline.Extent.Height > timeline.Viewport.Height);
                Assert.True(timeline.Extent.Width > timeline.Viewport.Width);
                Assert.True(children.Extent.Height > children.Viewport.Height);
                void Wheel(ScrollViewer section)
                {
                    var point = section.TranslatePoint(new Point(section.Bounds.Width / 2, section.Bounds.Height / 2), window).Value;
                    window.MouseMove(point, RawInputModifiers.None);
                    window.MouseWheel(point, new Vector(0, -2), RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                var timelineStart = timeline.Offset.Y;
                var childrenStart = children.Offset.Y;
                layers.Offset = default;
                Wheel(layers);
                Assert.True(layers.Offset.Y > 0);
                Assert.Equal(timelineStart, timeline.Offset.Y);
                Assert.Equal(childrenStart, children.Offset.Y);
                var layerOffset = layers.Offset.Y;
                timeline.Offset = default;
                Wheel(timeline);
                Assert.True(timeline.Offset.Y > 0);
                Assert.Equal(layerOffset, layers.Offset.Y);
                Assert.Equal(childrenStart, children.Offset.Y);
                var timelineOffset = timeline.Offset.Y;
                children.Offset = default;
                Wheel(children);
                Assert.True(children.Offset.Y > 0);
                Assert.Equal(layerOffset, layers.Offset.Y);
                Assert.Equal(timelineOffset, timeline.Offset.Y);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Panel_ShortTimelineIsLeftAlignedWithDarkerBackground()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            using var panel = new TimelinePanel();
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            model.EndFrame = 1;
            var window = new Window { Content = panel, Width = 1100, Height = 460 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var scroll = panel.FindControl<ScrollViewer>("TimelineScroll");
                var layers = panel.FindControl<ScrollViewer>("LayersScroll");
                var surface = panel.FindControl<Panel>("SurfaceHost").Children.Single();
                Assert.True(surface.Bounds.Width < scroll.Viewport.Width);
                var start = surface.TranslatePoint(default, scroll).Value;
                Assert.InRange(start.X, 0, 1);
                using var rendered = window.CaptureRenderedFrame();
                Assert.NotNull(rendered);
                using var buffer = rendered.Lock();
                int Pixel(Control control, Point position)
                {
                    var point = control.TranslatePoint(position, window).Value * window.RenderScaling;
                    return System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address,
                        (int)Math.Round(point.Y) * buffer.RowBytes + (int)Math.Round(point.X) * 4);
                }
                var timeline = Pixel(scroll, new Point(scroll.Bounds.Width / 2, scroll.Bounds.Height - 30));
                var adjacent = Pixel(layers, new Point(layers.Bounds.Width - 20, layers.Bounds.Height - 30));
                for (var shift = 0; shift <= 16; shift += 8)
                    Assert.True(((timeline >> shift) & 255) < ((adjacent >> shift) & 255));
            }
            finally { window.Close(); }
        });
    }
}
