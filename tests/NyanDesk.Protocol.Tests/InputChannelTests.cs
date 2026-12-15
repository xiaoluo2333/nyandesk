using System.Text;
using NyanDesk.Protocol.Input;
using NyanDesk.Protocol.Media;

namespace NyanDesk.Protocol.Tests;

/// <summary>Input channel, cursor prediction and video fragmentation tests.</summary>
public sealed class InputChannelTests
{
    [Fact]
    public void InputEventsRoundTrip()
    {
        InputEvent[] events =
        [
            new InputEvent
            {
                Kind = InputEventKind.MouseMove,
                Flags = InputEventFlags.Absolute,
                X = 32000,
                Y = 64000,
            },
            new InputEvent
            {
                Kind = InputEventKind.MouseButton,
                Flags = InputEventFlags.Pressed,
                Buttons = 1,
                X = 100,
                Y = 200,
            },
            new InputEvent
            {
                Kind = InputEventKind.Wheel,
                WheelHorizontal = -1,
                WheelVertical = 120,
            },
            new InputEvent
            {
                Kind = InputEventKind.Key,
                Flags = InputEventFlags.Pressed | InputEventFlags.Repeat,
                KeyCode = VirtualKeys.F5,
                Modifiers = 2,
            },
            new InputEvent
            {
                Kind = InputEventKind.Text,
                Text = "喵 desk",
            },
        ];

        byte[] encoded = InputEventCodec.Encode(events);
        InputEvent[] decoded = InputEventCodec.Decode(encoded);

        Assert.Equal(events.Length, decoded.Length);
        Assert.Equal(32000, decoded[0].X);
        Assert.Equal(1U, decoded[1].Buttons);
        Assert.Equal(-1, decoded[2].WheelHorizontal);
        Assert.Equal(120, decoded[2].WheelVertical);
        Assert.Equal(VirtualKeys.F5, decoded[3].KeyCode);
        Assert.Equal("喵 desk", decoded[4].Text);
    }

    [Fact]
    public void InputCodecRejectsOversizedDatagrams()
    {
        InputEvent[] events = [.. Enumerable.Range(0, InputEventCodec.MaxEvents + 1)
            .Select(_ => new InputEvent { Kind = InputEventKind.MouseMove })];

        Assert.Throws<ProtocolException>(() => InputEventCodec.Encode(events));
        Assert.Throws<ProtocolException>(() => InputEventCodec.Decode([0]));
        Assert.Throws<ProtocolException>(() => InputEventCodec.Decode([1, 9]));
    }

    [Fact]
    public void ReleaseAllEmitsKeyUpsForHeldInput()
    {
        var tracker = new InputStateTracker();
        tracker.Track(new InputEvent { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = VirtualKeys.LeftShift });
        tracker.Track(new InputEvent { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = 0x41 });
        tracker.Track(new InputEvent { Kind = InputEventKind.MouseButton, Flags = InputEventFlags.Pressed, Buttons = 1 });

        IReadOnlyList<InputEvent> release = tracker.ReleaseAll();
        Assert.Equal(3, release.Count);
        Assert.All(release, item => Assert.Equal(InputEventFlags.None, item.Flags));
        Assert.Contains(release, item => item.Kind == InputEventKind.MouseButton && item.Buttons == 1);
        Assert.Empty(tracker.PressedKeys);
        Assert.Equal(0U, tracker.Buttons);
    }

    [Fact]
    public void InputRateLimiterDropsExcessEventsAndRecovers()
    {
        var limiter = new InputRateLimiter(eventsPerSecond: 100, burst: 10);
        Assert.True(limiter.TryAcquire(10, 0));
        Assert.False(limiter.TryAcquire(1, 0));
        Assert.Equal(1, limiter.DroppedEvents);

        // 100 ms later 10 tokens are available again.
        Assert.True(limiter.TryAcquire(10, 100 * System.Diagnostics.Stopwatch.Frequency / 1000));
    }

    [Theory]
    [InlineData("KeyA", 0x41u)]
    [InlineData("Digit7", 0x37u)]
    [InlineData("F12", 0x7Bu)]
    [InlineData("ArrowLeft", 0x25u)]
    [InlineData("Enter", 0x0Du)]
    [InlineData("unknown-key", 0u)]
    public void KeyNamesMapToVirtualKeys(string name, uint expected) =>
        Assert.Equal(expected, KeyCodeMap.FromName(name));

    [Fact]
    public void CursorUpdateRoundTrips()
    {
        var update = new CursorUpdate(1234, 5678, Visible: true, ShapeId: 7);
        byte[] payload = update.Encode();
        Assert.Equal(CursorUpdate.EncodedSize, payload.Length);
        Assert.Equal(update, CursorUpdate.Decode(payload));
    }

    [Fact]
    public void CursorPredictorSnapsToCorrections()
    {
        var predictor = new CursorPredictor();
        predictor.ApplyCorrection(1000, 1000);
        predictor.ApplyMove(20, -10);

        Assert.Equal(1020, predictor.X);
        Assert.Equal(990, predictor.Y);
        Assert.Equal(1000, predictor.LastServerPosition.X);

        predictor.ApplyCorrection(1010, 990);
        Assert.Equal(0, predictor.Error);
        Assert.Equal(1010, predictor.X);
    }

    [Fact]
    public void VideoFramesFragmentAndReassemble()
    {
        byte[] frame = new byte[2500];
        Random.Shared.NextBytes(frame);

        IReadOnlyList<byte[]> fragments = VideoFrameCodec.Fragment(9, frame, (ushort)VideoFrameFlags.Keyframe);
        Assert.Equal(3, fragments.Count);

        var reassembler = new VideoFrameReassembler(() => 0);
        byte[]? assembled = null;
        foreach (byte[] fragment in fragments)
        {
            assembled = reassembler.Add(fragment) ?? assembled;
        }

        Assert.Equal(frame, assembled);
        Assert.True(VideoFrameCodec.TryReadHeader(fragments[0], out ulong frameId, out ushort index,
            out ushort count, out uint size, out ushort flags));
        Assert.Equal(9UL, frameId);
        Assert.Equal(0, index);
        Assert.Equal(3, count);
        Assert.Equal(2500U, size);
        Assert.True(((VideoFrameFlags)flags).HasFlag(VideoFrameFlags.Keyframe));
        Assert.True(((VideoFrameFlags)flags).HasFlag(VideoFrameFlags.FragmentStart));
    }

    [Fact]
    public void IncompleteVideoFrameExpires()
    {
        long now = 0;
        var reassembler = new VideoFrameReassembler(() => now);
        IReadOnlyList<byte[]> fragments = VideoFrameCodec.Fragment(1, new byte[4096]);

        Assert.Null(reassembler.Add(fragments[0]));
        now = 250;
        Assert.Null(reassembler.Add(fragments[1]));
        Assert.Equal(1, reassembler.DroppedFrames);
    }

    [Fact]
    public void TextEventRejectsLongStrings()
    {
        var inputEvent = new InputEvent
        {
            Kind = InputEventKind.Text,
            Text = new string('x', InputEventCodec.MaxTextBytes + 1),
        };

        Assert.Throws<ProtocolException>(() => InputEventCodec.Encode([inputEvent]));
    }

    [Fact]
    public void EncodedInputStaysCompact()
    {
        InputEvent[] events =
        [
            new InputEvent { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = VirtualKeys.Space },
            new InputEvent { Kind = InputEventKind.Text, Text = Encoding.UTF8.GetString("喵"u8) },
        ];

        byte[] encoded = InputEventCodec.Encode(events);
        Assert.True(encoded.Length < 100);
    }
}
